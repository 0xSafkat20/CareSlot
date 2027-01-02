using CareSlot.Api.Domain;

namespace CareSlot.Api.Services;

public sealed record HoldRequest(Guid SlotId, Guid PatientId, string Actor);
public sealed record ConfirmRequest(Guid AppointmentId, string IdempotencyKey, string Actor);
public sealed record RescheduleRequest(Guid AppointmentId, Guid NewSlotId, string Actor);
public sealed record JoinWaitlistRequest(
    Guid PatientId, Guid DoctorId, DateOnly? PreferredDate, string? Note, string Actor);
/// <summary>Appointment plus the waitlist entry offered the freed slot, if any.</summary>
public sealed record BookingOutcome(Appointment Appointment, WaitlistEntry? Promoted);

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
    Task<Patient?> FindPatientAsync(Guid patientId, CancellationToken ct = default);
    Task<Doctor?> FindDoctorAsync(Guid doctorId, CancellationToken ct = default);
    Task<WaitlistEntry?> FindWaitlistEntryAsync(Guid entryId, CancellationToken ct = default);
    Task<IReadOnlyList<WaitlistEntry>> ListWaitlistAsync(Guid? doctorId, CancellationToken ct = default);
    Task AddWaitlistEntryAsync(WaitlistEntry entry, CancellationToken ct = default);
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
        => (await CancelWithPromotionAsync(appointmentId, actor, ct)).Appointment;

    /// <summary>
    /// Cancels, then offers the freed slot to the earliest matching waitlist
    /// entry (same doctor, preferred date matches the slot day or is unset,
    /// not the cancelling patient). The offer is a normal 10-minute hold.
    /// </summary>
    public async Task<BookingOutcome> CancelWithPromotionAsync(
        Guid appointmentId, string actor, CancellationToken ct = default)
    {
        var appointment = await store.FindAppointmentAsync(appointmentId, ct)
            ?? throw new BookingNotFoundException($"Appointment {appointmentId} was not found.");

        if (appointment.Status is AppointmentStatus.Cancelled or AppointmentStatus.Expired)
            return new BookingOutcome(appointment, null);

        var wasConfirmed = appointment.Status == AppointmentStatus.Confirmed;
        var old = appointment.Status.ToString();
        var freedSlot = appointment.Slot;
        appointment.Status = AppointmentStatus.Cancelled;
        appointment.HoldExpiresAt = null;
        appointment.UpdatedAt = Now;

        await AuditAsync(appointment, "Cancelled", actor, old,
            nameof(AppointmentStatus.Cancelled), ct);
        if (wasConfirmed && freedSlot is not null)
            await QueueMessageAsync(appointment, "Cancellation", Now,
                $"CareSlot (mock): your appointment with {DoctorName(freedSlot)} on {freedSlot.StartsAt:yyyy-MM-dd HH:mm} UTC was cancelled.", ct);
        await store.SaveChangesAsync(ct);

        WaitlistEntry? promoted = null;
        if (wasConfirmed && freedSlot is not null && freedSlot.StartsAt > Now)
            promoted = await PromoteWaitlistAsync(freedSlot, actor,
                excludingPatientId: appointment.PatientId, ct);
        return new BookingOutcome(appointment, promoted);
    }

    /// <summary>
    /// Moves a confirmed appointment to a new slot. Conflict-safe: stale
    /// holds for the new slot's doctor expire first and the same half-open
    /// overlap check as hold/confirm runs (excluding the appointment
    /// itself); the DB partial unique index is the final guard. The freed
    /// old slot is offered to the waitlist like a cancellation.
    /// </summary>
    public async Task<BookingOutcome> RescheduleAsync(RescheduleRequest request, CancellationToken ct = default)
    {
        var appointment = await store.FindAppointmentAsync(request.AppointmentId, ct)
            ?? throw new BookingNotFoundException($"Appointment {request.AppointmentId} was not found.");
        if (appointment.Status != AppointmentStatus.Confirmed)
            throw new BookingConflictException(
                $"Only a confirmed appointment can be rescheduled (this one is {appointment.Status}).");

        var oldSlot = appointment.Slot
            ?? await store.FindSlotAsync(appointment.SlotId, ct)
            ?? throw new BookingNotFoundException($"Slot {appointment.SlotId} was not found.");
        if (request.NewSlotId == oldSlot.Id)
            throw new BookingConflictException("The appointment is already on that slot.");

        var newSlot = await store.FindSlotAsync(request.NewSlotId, ct)
            ?? throw new BookingNotFoundException($"Slot {request.NewSlotId} was not found.");
        if (newSlot.EndsAt <= Now)
            throw new BookingConflictException("The new slot is already in the past.");

        await ExpireStaleHoldsAsync(newSlot.DoctorId, ct);
        await ExpireStaleOffersAsync(newSlot.DoctorId, ct);
        await EnsureNoConflictAsync(newSlot, excludingAppointmentId: appointment.Id, ct);

        appointment.SlotId = newSlot.Id;
        appointment.Slot = newSlot;
        appointment.UpdatedAt = Now;
        await AuditAsync(appointment, "Rescheduled", request.Actor,
            $"{DoctorName(oldSlot)} {oldSlot.StartsAt:yyyy-MM-dd HH:mm} UTC",
            $"{DoctorName(newSlot)} {newSlot.StartsAt:yyyy-MM-dd HH:mm} UTC", ct);
        await QueueMessageAsync(appointment, "Reschedule", Now,
            $"CareSlot (mock): your appointment moved to {DoctorName(newSlot)} on {newSlot.StartsAt:yyyy-MM-dd HH:mm} UTC.", ct);
        await store.SaveChangesAsync(ct);

        WaitlistEntry? promoted = null;
        if (oldSlot.StartsAt > Now)
            promoted = await PromoteWaitlistAsync(oldSlot, request.Actor,
                excludingPatientId: appointment.PatientId, ct);
        return new BookingOutcome(appointment, promoted);
    }

    public async Task<WaitlistEntry> JoinWaitlistAsync(JoinWaitlistRequest request, CancellationToken ct = default)
    {
        _ = await store.FindPatientAsync(request.PatientId, ct)
            ?? throw new BookingNotFoundException($"Patient {request.PatientId} was not found.");
        _ = await store.FindDoctorAsync(request.DoctorId, ct)
            ?? throw new BookingNotFoundException($"Doctor {request.DoctorId} was not found.");
        if (request.PreferredDate is { } day && day < DateOnly.FromDateTime(Now.UtcDateTime))
            throw new BookingConflictException("The preferred date is in the past.");

        await ExpireStaleOffersAsync(request.DoctorId, ct);
        var existing = (await store.ListWaitlistAsync(request.DoctorId, ct)).Any(w =>
            w.PatientId == request.PatientId
            && w.Status is WaitlistStatus.Waiting or WaitlistStatus.Offered
            && w.PreferredDate == request.PreferredDate);
        if (existing)
            throw new BookingConflictException(
                "This patient is already on the waitlist for this doctor and date.");

        var entry = new WaitlistEntry
        {
            PatientId = request.PatientId,
            DoctorId = request.DoctorId,
            PreferredDate = request.PreferredDate,
            Note = string.IsNullOrWhiteSpace(request.Note) ? null : request.Note.Trim(),
            Status = WaitlistStatus.Waiting,
            CreatedBy = request.Actor,
            CreatedAt = Now,
            UpdatedAt = Now
        };
        await store.AddWaitlistEntryAsync(entry, ct);
        await AuditWaitlistAsync(entry, "WaitlistJoined", request.Actor, null,
            $"Waiting for {entry.Doctor?.FullName ?? "doctor"}"
            + (entry.PreferredDate is { } d ? $" on {d:yyyy-MM-dd}" : " (any date)"), ct);
        await store.SaveChangesAsync(ct);
        return entry;
    }

    public async Task<IReadOnlyList<WaitlistEntry>> ListWaitlistAsync(
        Guid? doctorId, CancellationToken ct = default)
    {
        await ExpireStaleOffersAsync(doctorId, ct);
        var entries = await store.ListWaitlistAsync(doctorId, ct);
        return entries.OrderBy(w => w.CreatedAt).ThenBy(w => w.Id).ToList();
    }

    public async Task<WaitlistEntry> CancelWaitlistAsync(Guid entryId, string actor, CancellationToken ct = default)
    {
        var entry = await store.FindWaitlistEntryAsync(entryId, ct)
            ?? throw new BookingNotFoundException($"Waitlist entry {entryId} was not found.");
        if (entry.Status is WaitlistStatus.Cancelled or WaitlistStatus.Expired
            or WaitlistStatus.Accepted)
            return entry;

        var offeredSlot = entry.OfferedSlot;
        var promotedId = entry.PromotedAppointmentId;
        var old = entry.Status.ToString();
        entry.Status = WaitlistStatus.Cancelled;
        entry.OfferExpiresAt = null;
        entry.UpdatedAt = Now;
        await AuditWaitlistAsync(entry, "WaitlistCancelled", actor, old,
            nameof(WaitlistStatus.Cancelled), ct);
        // Declining an offer releases its hold so the next patient can be offered.
        if (promotedId is { } holdId
            && await store.FindAppointmentAsync(holdId, ct) is { Status: AppointmentStatus.Held } hold)
        {
            hold.Status = AppointmentStatus.Cancelled;
            hold.HoldExpiresAt = null;
            hold.UpdatedAt = Now;
            await AuditAsync(hold, "Cancelled", actor,
                nameof(AppointmentStatus.Held), nameof(AppointmentStatus.Cancelled), ct);
        }
        await store.SaveChangesAsync(ct);

        if (offeredSlot is not null && offeredSlot.StartsAt > Now)
            await PromoteWaitlistAsync(offeredSlot, actor, excludingPatientId: null, ct);
        return entry;
    }

    /// <summary>Accepts a live offer: confirms its hold idempotently.</summary>
    public async Task<BookingOutcome> AcceptWaitlistOfferAsync(
        Guid entryId, string actor, CancellationToken ct = default)
    {
        var entry = await store.FindWaitlistEntryAsync(entryId, ct)
            ?? throw new BookingNotFoundException($"Waitlist entry {entryId} was not found.");
        if (entry.Status == WaitlistStatus.Accepted
            && entry.PromotedAppointmentId is { } doneId
            && await store.FindAppointmentAsync(doneId, ct) is { } done)
            return new BookingOutcome(done, entry);
        if (entry.Status != WaitlistStatus.Offered || entry.PromotedAppointmentId is not { } holdId)
            throw new BookingConflictException("This waitlist entry has no live offer to accept.");
        if (entry.OfferExpiresAt is not { } expiry || expiry <= Now)
        {
            await ExpireStaleOffersAsync(entry.DoctorId, ct);
            throw new BookingConflictException(
                "The offer has expired and the slot was offered to the next patient.");
        }

        var appointment = await ConfirmAsync(
            new ConfirmRequest(holdId, $"waitlist-{entry.Id}", actor), ct);
        entry.Status = WaitlistStatus.Accepted;
        entry.OfferExpiresAt = null;
        entry.UpdatedAt = Now;
        await AuditWaitlistAsync(entry, "WaitlistAccepted", actor,
            nameof(WaitlistStatus.Offered), nameof(WaitlistStatus.Accepted), ct);
        await store.SaveChangesAsync(ct);
        return new BookingOutcome(appointment, entry);
    }

    /// <summary>
    /// Offers a freed slot to the earliest matching Waiting entry and
    /// reserves it with a 10-minute hold. Returns null when nobody matches
    /// or the slot is already blocked again.
    /// </summary>
    private async Task<WaitlistEntry?> PromoteWaitlistAsync(
        Slot slot, string actor, Guid? excludingPatientId, CancellationToken ct)
    {
        await ExpireStaleOffersAsync(slot.DoctorId, ct);
        var slotDay = DateOnly.FromDateTime(slot.StartsAt.UtcDateTime);
        var entry = (await store.ListWaitlistAsync(slot.DoctorId, ct))
            .Where(w => w.Status == WaitlistStatus.Waiting
                        && w.PatientId != excludingPatientId
                        && (w.PreferredDate is null || w.PreferredDate == slotDay))
            .OrderBy(w => w.CreatedAt).ThenBy(w => w.Id)
            .FirstOrDefault();
        if (entry is null) return null;

        try
        {
            await EnsureNoConflictAsync(slot, excludingAppointmentId: null, ct);
        }
        catch (BookingConflictException)
        {
            return null; // someone else took it first; entry keeps waiting
        }

        var hold = new Appointment
        {
            SlotId = slot.Id,
            Slot = slot,
            PatientId = entry.PatientId,
            Patient = entry.Patient,
            Status = AppointmentStatus.Held,
            HoldExpiresAt = Now + HoldDuration,
            CreatedBy = actor,
            CreatedAt = Now,
            UpdatedAt = Now
        };
        await store.AddAppointmentAsync(hold, ct);
        entry.Status = WaitlistStatus.Offered;
        entry.OfferedSlotId = slot.Id;
        entry.OfferedSlot = slot;
        entry.PromotedAppointmentId = hold.Id;
        entry.OfferExpiresAt = hold.HoldExpiresAt;
        entry.UpdatedAt = Now;
        await AuditAsync(hold, "WaitlistHoldCreated", actor, null,
            $"Held until {hold.HoldExpiresAt:O} for waitlist entry {entry.Id}", ct);
        await AuditWaitlistAsync(entry, "WaitlistOffered", actor,
            nameof(WaitlistStatus.Waiting),
            $"Offered {DoctorName(slot)} {slot.StartsAt:yyyy-MM-dd HH:mm} UTC until {entry.OfferExpiresAt:O}", ct);
        await QueueMessageAsync(hold, "WaitlistOffer", Now,
            $"CareSlot (mock): a slot opened with {DoctorName(slot)} on {slot.StartsAt:yyyy-MM-dd HH:mm} UTC. "
            + $"It is held for you until {entry.OfferExpiresAt:HH:mm} UTC - please confirm soon.", ct);
        await store.SaveChangesAsync(ct);
        return entry;
    }

    /// <summary>
    /// Lazy sweeper: expired offers release their hold, the entry expires,
    /// and the slot is offered to the next matching patient. Runs before
    /// waitlist reads/joins/promotions so no background job is required.
    /// </summary>
    private async Task ExpireStaleOffersAsync(Guid? doctorId, CancellationToken ct)
    {
        var stale = (await store.ListWaitlistAsync(doctorId, ct))
            .Where(w => w.Status == WaitlistStatus.Offered
                        && (w.OfferExpiresAt is not { } expiry || expiry <= Now))
            .ToList();
        foreach (var entry in stale)
        {
            var slot = entry.OfferedSlot
                ?? (entry.OfferedSlotId is { } slotId
                    ? await store.FindSlotAsync(slotId, ct) : null);
            if (entry.PromotedAppointmentId is { } holdId
                && await store.FindAppointmentAsync(holdId, ct) is { Status: AppointmentStatus.Held } hold)
            {
                hold.Status = AppointmentStatus.Expired;
                hold.HoldExpiresAt = null;
                hold.UpdatedAt = Now;
                await AuditAsync(hold, "HoldExpired", "system",
                    nameof(AppointmentStatus.Held), nameof(AppointmentStatus.Expired), ct);
            }
            entry.Status = WaitlistStatus.Expired;
            entry.OfferExpiresAt = null;
            entry.UpdatedAt = Now;
            await AuditWaitlistAsync(entry, "WaitlistOfferExpired", "system",
                nameof(WaitlistStatus.Offered), nameof(WaitlistStatus.Expired), ct);
            await store.SaveChangesAsync(ct);
            if (slot is not null && slot.StartsAt > Now)
                await PromoteWaitlistAsync(slot, "system", excludingPatientId: null, ct);
        }
    }

    private Task AuditWaitlistAsync(WaitlistEntry entry, string action, string actor,
        string? oldValue, string? newValue, CancellationToken ct)
        => store.AddAuditAsync(new AuditEntry
        {
            EntityType = nameof(WaitlistEntry),
            EntityId = entry.Id,
            Action = action,
            Actor = actor,
            OldValue = oldValue,
            NewValue = newValue,
            CreatedAt = Now
        }, ct);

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
