using CareSlot.Api.Domain;
using CareSlot.Api.Services;
using Microsoft.EntityFrameworkCore;

namespace CareSlot.Api.Data;

public sealed class EfBookingStore(CareSlotDbContext db) : IBookingStore
{
    public Task<Slot?> FindSlotAsync(Guid slotId, CancellationToken ct = default)
        => db.Slots.Include(s => s.Doctor).FirstOrDefaultAsync(s => s.Id == slotId, ct);

    public async Task<IReadOnlyList<Slot>> ListSlotsAsync(
        Guid? doctorId, DateTimeOffset from, DateTimeOffset to, CancellationToken ct = default)
        => await db.Slots.Include(s => s.Doctor)
            .Where(s => s.StartsAt >= from && s.EndsAt <= to
                        && (doctorId == null || s.DoctorId == doctorId))
            .OrderBy(s => s.StartsAt)
            .ToListAsync(ct);

    public Task<Appointment?> FindAppointmentAsync(Guid appointmentId, CancellationToken ct = default)
        => db.Appointments.Include(a => a.Slot!).ThenInclude(s => s.Doctor).Include(a => a.Patient)
            .FirstOrDefaultAsync(a => a.Id == appointmentId, ct);

    public Task<Appointment?> FindByIdempotencyKeyAsync(string key, CancellationToken ct = default)
        => db.Appointments.Include(a => a.Slot!).ThenInclude(s => s.Doctor).Include(a => a.Patient)
            .FirstOrDefaultAsync(a => a.IdempotencyKey == key, ct);

    public async Task<IReadOnlyList<Appointment>> ListAppointmentsForDoctorAsync(
        Guid doctorId, CancellationToken ct = default)
        => await db.Appointments.Include(a => a.Slot)
            .Where(a => a.Slot != null && a.Slot.DoctorId == doctorId)
            .ToListAsync(ct);

    public async Task AddAppointmentAsync(Appointment appointment, CancellationToken ct = default)
        => await db.Appointments.AddAsync(appointment, ct);

    public async Task AddAuditAsync(AuditEntry entry, CancellationToken ct = default)
        => await db.AuditEntries.AddAsync(entry, ct);

    public async Task AddReminderAsync(ReminderLog entry, CancellationToken ct = default)
        => await db.ReminderLogs.AddAsync(entry, ct);

    public Task SaveChangesAsync(CancellationToken ct = default)
        => db.SaveChangesAsync(ct);
}
