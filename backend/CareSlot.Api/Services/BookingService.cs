using CareSlot.Api.Domain;

namespace CareSlot.Api.Services;

public sealed record HoldRequest(Guid SlotId, Guid PatientId, string Actor);
public sealed record ConfirmRequest(Guid AppointmentId, string IdempotencyKey, string Actor);

public sealed class BookingConflictException(string message) : Exception(message);
public sealed class BookingNotFoundException(string message) : Exception(message);

/// <summary>
/// Storage abstraction so the booking rules can be unit-tested without a
/// database and backed by EF Core in the API.
/// </summary>
public interface IBookingStore
{
    Task<Slot?> FindSlotAsync(Guid slotId, CancellationToken ct = default);
    Task<IReadOnlyList<Slot>> ListSlotsAsync(Guid? doctorId, DateTimeOffset from, DateTimeOffset to, CancellationToken ct = default);
    Task<Appointment?> FindAppointmentAsync(Guid appointmentId, CancellationToken ct = default);
    Task<Appointment?> FindByIdempotencyKeyAsync(string key, CancellationToken ct = default);
    Task<IReadOnlyList<Appointment>> ListAppointmentsForDoctorAsync(Guid doctorId, CancellationToken ct = default);
    Task AddAppointmentAsync(Appointment appointment, CancellationToken ct = default);
    Task AddAuditAsync(AuditEntry entry, CancellationToken ct = default);
    Task AddReminderAsync(ReminderLog entry, CancellationToken ct = default);
    Task SaveChangesAsync(CancellationToken ct = default);
}

/// <summary>
/// Core booking rules: expiring holds, interval-conflict detection,
/// idempotent confirmation, and audit logging on every state change.
/// </summary>
public sealed class BookingService(IBookingStore store, TimeProvider clock)
{
    public static readonly TimeSpan HoldDuration = TimeSpan.FromMinutes(10);

    private DateTimeOffset Now => clock.GetUtcNow();

    public async Task<Appointment> HoldAsync(HoldRequest request, CancellationToken ct = default)
    {
        var slot = await store.FindSlotAsync(request.SlotId, ct)
            ?? throw new BookingNotFoundException($"Slot {request.SlotId} was not found.");

        if (slot.EndsAt <= Now)
            throw new BookingConflictException("This slot is already in the past.");

        await ExpireStaleHoldsAsync(slot.DoctorId, ct);
        await EnsureNoConflictAsync(slot, excludingAppointmentId: null, ct);

        var appointment = new Appointment
        {
            SlotId = slot.Id,
            Slot = slot,
            PatientId = request.PatientId,
            Status = AppointmentStatus.Held,
            HoldExpiresAt = Now + HoldDuration,
            CreatedBy = request.Actor,
            CreatedAt = Now,
            UpdatedAt = Now
        };

        await store.AddAppointmentAsync(appointment, ct);
        await AuditAsync(appointment, "HoldCreated", request.Actor, null,
            $"Held until {appointment.HoldExpiresAt:O}", ct);
        await store.SaveChangesAsync(ct);
        return appointment;
    }

    public async Task<Appointment> ConfirmAsync(ConfirmRequest request, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(request.IdempotencyKey))
            throw new BookingConflictException("An idempotency key is required to confirm.");

        // A retried confirm with the same key returns the original booking.
        var existing = await store.FindByIdempotencyKeyAsync(request.IdempotencyKey, ct);
        if (existing is not null)
            return existing;

        var appointment = await store.FindAppointmentAsync(request.AppointmentId, ct)
            ?? throw new BookingNotFoundException($"Appointment {request.AppointmentId} was not found.");

        if (appointment.Status == AppointmentStatus.Confirmed)
            return appointment;

        if (appointment.Status != AppointmentStatus.Held)
            throw new BookingConflictException($"A {appointment.Status} appointment cannot be confirmed.");

        if (!appointment.IsActiveHold(Now))
        {
            appointment.Status = AppointmentStatus.Expired;
            appointment.UpdatedAt = Now;
            await AuditAsync(appointment, "HoldExpired", request.Actor,
                nameof(AppointmentStatus.Held), nameof(AppointmentStatus.Expired), ct);
            await store.SaveChangesAsync(ct);
            throw new BookingConflictException("The hold has expired. Please hold the slot again.");
        }

        var slot = appointment.Slot
            ?? await store.FindSlotAsync(appointment.SlotId, ct)
            ?? throw new BookingNotFoundException($"Slot {appointment.SlotId} was not found.");

        await EnsureNoConflictAsync(slot, excludingAppointmentId: appointment.Id, ct);

        appointment.Status = AppointmentStatus.Confirmed;
        appointment.IdempotencyKey = request.IdempotencyKey;
        appointment.HoldExpiresAt = null;
        appointment.UpdatedAt = Now;

        await AuditAsync(appointment, "Confirmed", request.Actor,
            nameof(AppointmentStatus.Held), nameof(AppointmentStatus.Confirmed), ct);
        await QueueConfirmationAndReminderAsync(appointment, slot, ct);
        await store.SaveChangesAsync(ct);
        return appointment;
    }

    public async Task<Appointment> CancelAsync(Guid appointmentId, string actor, CancellationToken ct = default)
    {
        var appointment = await store.FindAppointmentAsync(appointmentId, ct)
            ?? throw new BookingNotFoundException($"Appointment {appointmentId} was not found.");

        if (appointment.Status is AppointmentStatus.Cancelled or AppointmentStatus.Expired)
            return appointment;

        var old = appointment.Status.ToString();
        appointment.Status = AppointmentStatus.Cancelled;
        appointment.HoldExpiresAt = null;
        appointment.UpdatedAt = Now;

        await AuditAsync(appointment, "Cancelled", actor, old,
            nameof(AppointmentStatus.Cancelled), ct);
        if (old == nameof(AppointmentStatus.Confirmed) && appointment.Slot is { } slot)
            await QueueMessageAsync(appointment, "Cancellation", Now,
                $"CareSlot (mock): your appointment with {DoctorName(slot)} on {slot.StartsAt:yyyy-MM-dd HH:mm} UTC was cancelled.", ct);
        await store.SaveChangesAsync(ct);
        return appointment;
    }

    public async Task<IReadOnlyList<Slot>> SearchAvailableSlotsAsync(
        Guid? doctorId, DateTimeOffset from, DateTimeOffset to, CancellationToken ct = default)
    {
        var slots = await store.ListSlotsAsync(doctorId, from, to, ct);
        var available = new List<Slot>();

        foreach (var slot in slots.OrderBy(s => s.StartsAt))
        {
            await ExpireStaleHoldsAsync(slot.DoctorId, ct);
            var appointments = await store.ListAppointmentsForDoctorAsync(slot.DoctorId, ct);
            var blocked = appointments.Any(a =>
                a.BlocksSlot(Now) && a.Slot is not null && a.Slot.Overlaps(slot.StartsAt, slot.EndsAt));
            if (!blocked)
                available.Add(slot);
        }

        return available;
    }

    private async Task EnsureNoConflictAsync(Slot slot, Guid? excludingAppointmentId, CancellationToken ct)
    {
        var appointments = await store.ListAppointmentsForDoctorAsync(slot.DoctorId, ct);
        var conflict = appointments.Any(a =>
            a.Id != excludingAppointmentId
            && a.BlocksSlot(Now)
            && a.Slot is not null
            && a.Slot.Overlaps(slot.StartsAt, slot.EndsAt));

        if (conflict)
            throw new BookingConflictException(
                "This time overlaps an existing hold or confirmed appointment for the doctor.");
    }

    private async Task ExpireStaleHoldsAsync(Guid doctorId, CancellationToken ct)
    {
        var appointments = await store.ListAppointmentsForDoctorAsync(doctorId, ct);
        var changed = false;
        foreach (var appointment in appointments.Where(a =>
                     a.Status == AppointmentStatus.Held && !a.IsActiveHold(Now)))
        {
            appointment.Status = AppointmentStatus.Expired;
            appointment.UpdatedAt = Now;
            await AuditAsync(appointment, "HoldExpired", "system",
                nameof(AppointmentStatus.Held), nameof(AppointmentStatus.Expired), ct);
            changed = true;
        }

        if (changed)
            await store.SaveChangesAsync(ct);
    }

    private static string DoctorName(Slot slot) => slot.Doctor?.FullName ?? "your doctor";

    private async Task QueueConfirmationAndReminderAsync(Appointment appointment, Slot slot, CancellationToken ct)
    {
        var when = slot.StartsAt.ToString("yyyy-MM-dd HH:mm");
        await QueueMessageAsync(appointment, "Confirmation", Now,
            $"CareSlot (mock): appointment confirmed with {DoctorName(slot)} on {when} UTC. Please arrive 10 minutes early.", ct);
        var reminderAt = slot.StartsAt.AddHours(-24);
        if (reminderAt < Now) reminderAt = Now;
        await QueueMessageAsync(appointment, "Reminder", reminderAt,
            $"CareSlot (mock): reminder - appointment with {DoctorName(slot)} on {when} UTC. Reply to reschedule.", ct);
    }

    private Task QueueMessageAsync(Appointment appointment, string kind,
        DateTimeOffset scheduledFor, string message, CancellationToken ct)
        => store.AddReminderAsync(new ReminderLog
        {
            AppointmentId = appointment.Id,
            Channel = "MockSms",
            Kind = kind,
            Recipient = appointment.Patient?.Phone ?? "mock-recipient",
            Message = message,
            Status = "QueuedMock",
            ScheduledFor = scheduledFor,
            CreatedAt = Now
        }, ct);

    private Task AuditAsync(Appointment appointment, string action, string actor,
        string? oldValue, string? newValue, CancellationToken ct)
        => store.AddAuditAsync(new AuditEntry
        {
            EntityType = nameof(Appointment),
            EntityId = appointment.Id,
            Action = action,
            Actor = actor,
            OldValue = oldValue,
            NewValue = newValue,
            CreatedAt = Now
        }, ct);
}
