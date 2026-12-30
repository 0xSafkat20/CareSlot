using CareSlot.Api.Data;
using CareSlot.Api.Domain;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace CareSlot.Api.Controllers;

public sealed record AuditResponse(Guid Id, string EntityType, Guid EntityId, string Action,
    string Actor, string? OldValue, string? NewValue, DateTimeOffset CreatedAt);
public sealed record DailyLoadResponse(string Doctor, DateOnly Day, int Confirmed, int Held, int Cancelled);
public sealed record DoctorReportResponse(string Doctor, int OfferedSlots, int Confirmed, int NoShows, int Completed);
public sealed record ReminderResponse(Guid Id, Guid AppointmentId, string Channel, string Kind,
    string Recipient, string Message, string Status, DateTimeOffset ScheduledFor,
    DateTimeOffset CreatedAt, string? Doctor, DateTimeOffset? AppointmentStartsAt);

/// <summary>Audit trail and operational reports for the frontend pages.</summary>
[ApiController]
[Route("api/[controller]")]
[Authorize(Policy = "CanView")]
public sealed class InsightsController(CareSlotDbContext db) : ControllerBase
{
    [HttpGet("audit")]
    public async Task<ActionResult<IReadOnlyList<AuditResponse>>> Audit(
        [FromQuery] int take = 100, CancellationToken ct = default)
    {
        var rows = await db.AuditEntries.AsNoTracking()
            .OrderByDescending(a => a.CreatedAt).Take(Math.Clamp(take, 1, 500)).ToListAsync(ct);
        return Ok(rows.Select(a => new AuditResponse(a.Id, a.EntityType, a.EntityId, a.Action,
            a.Actor, a.OldValue, a.NewValue, a.CreatedAt)).ToList());
    }

    /// <summary>Mock confirmation/reminder message log (nothing is really sent).</summary>
    [HttpGet("reminders")]
    public async Task<ActionResult<IReadOnlyList<ReminderResponse>>> Reminders(
        [FromQuery] int take = 100, CancellationToken ct = default)
    {
        var rows = await db.ReminderLogs.AsNoTracking()
            .Include(r => r.Appointment!).ThenInclude(a => a.Slot!).ThenInclude(s => s.Doctor)
            .OrderByDescending(r => r.CreatedAt).ThenBy(r => r.ScheduledFor)
            .Take(Math.Clamp(take, 1, 500)).ToListAsync(ct);
        return Ok(rows.Select(r => new ReminderResponse(r.Id, r.AppointmentId, r.Channel, r.Kind,
            r.Recipient, r.Message, r.Status, r.ScheduledFor, r.CreatedAt,
            r.Appointment?.Slot?.Doctor?.FullName, r.Appointment?.Slot?.StartsAt)).ToList());
    }

    [HttpGet("reports/daily-load")]
    public async Task<ActionResult<IReadOnlyList<DailyLoadResponse>>> DailyLoad(CancellationToken ct)
    {
        var rows = await db.Appointments.AsNoTracking().Include(a => a.Slot!).ThenInclude(s => s.Doctor)
            .ToListAsync(ct);
        return Ok(rows.Where(a => a.Slot?.Doctor is not null)
            .GroupBy(a => new { Doctor = a.Slot!.Doctor!.FullName, Day = DateOnly.FromDateTime(a.Slot.StartsAt.UtcDateTime) })
            .Select(g => new DailyLoadResponse(g.Key.Doctor, g.Key.Day,
                g.Count(a => a.Status == AppointmentStatus.Confirmed),
                g.Count(a => a.Status == AppointmentStatus.Held),
                g.Count(a => a.Status == AppointmentStatus.Cancelled)))
            .OrderBy(r => r.Day).ThenBy(r => r.Doctor).ToList());
    }

    [HttpGet("reports/doctors")]
    public async Task<ActionResult<IReadOnlyList<DoctorReportResponse>>> Doctors(CancellationToken ct)
    {
        var doctors = await db.Doctors.AsNoTracking().OrderBy(d => d.FullName).ToListAsync(ct);
        var slots = await db.Slots.AsNoTracking().ToListAsync(ct);
        var appointments = await db.Appointments.AsNoTracking().Include(a => a.Slot).ToListAsync(ct);
        return Ok(doctors.Select(d => new DoctorReportResponse(d.FullName,
            slots.Count(s => s.DoctorId == d.Id),
            appointments.Count(a => a.Slot?.DoctorId == d.Id && a.Status == AppointmentStatus.Confirmed),
            appointments.Count(a => a.Slot?.DoctorId == d.Id && a.Status == AppointmentStatus.NoShow),
            appointments.Count(a => a.Slot?.DoctorId == d.Id && a.Status == AppointmentStatus.Completed))).ToList());
    }
}
