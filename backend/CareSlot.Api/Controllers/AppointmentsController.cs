using System.Security.Claims;
using CareSlot.Api.Data;
using CareSlot.Api.Domain;
using CareSlot.Api.Dtos;
using CareSlot.Api.Services;
using Microsoft.EntityFrameworkCore;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace CareSlot.Api.Controllers;

[ApiController]
[Route("api/[controller]")]
public sealed class AppointmentsController(BookingService booking, CareSlotDbContext db) : ControllerBase
{
    private string Actor => User.FindFirstValue(ClaimTypes.Email) ?? "anonymous";
    private Guid? DoctorClaimId =>
        Guid.TryParse(User.FindFirstValue("doctor_id"), out var id) ? id : null;

    /// <summary>
    /// Appointments list with search/filter/pagination. Patient name/phone are
    /// care data, so Viewer is excluded (CanViewNotes policy) and a Doctor is
    /// always scoped to their own appointments, whatever filters they pass.
    /// Filters: search (patient name or phone, case-insensitive substring),
    /// date (yyyy-MM-dd, slot start day in UTC), doctorId, status.
    /// </summary>
    [HttpGet]
    [Authorize(Policy = "CanViewNotes")]
    public async Task<ActionResult<PagedAppointments>> List(
        [FromQuery] string? search,
        [FromQuery] DateOnly? date,
        [FromQuery] Guid? doctorId,
        [FromQuery] string? status,
        [FromQuery] int page = 1,
        [FromQuery] int pageSize = 20,
        CancellationToken ct = default)
    {
        AppointmentStatus? statusFilter = null;
        if (!string.IsNullOrWhiteSpace(status))
        {
            if (!Enum.TryParse<AppointmentStatus>(status, ignoreCase: true, out var parsed))
                return BadRequest(new { error = $"Unknown status '{status}'." });
            statusFilter = parsed;
        }
        page = Math.Max(1, page);
        pageSize = Math.Clamp(pageSize, 1, 100);

        var query = db.Appointments.AsNoTracking()
            .Include(a => a.Patient)
            .Include(a => a.Slot!).ThenInclude(s => s.Doctor)
            .AsQueryable();

        if (User.IsInRole(nameof(UserRole.Doctor)))
        {
            if (DoctorClaimId is not { } ownDoctorId) return Forbid();
            query = query.Where(a => a.Slot!.DoctorId == ownDoctorId);
        }
        if (doctorId is { } wantedDoctor)
            query = query.Where(a => a.Slot!.DoctorId == wantedDoctor);
        if (statusFilter is { } wantedStatus)
            query = query.Where(a => a.Status == wantedStatus);
        if (date is { } day)
        {
            var from = new DateTimeOffset(day.ToDateTime(TimeOnly.MinValue), TimeSpan.Zero);
            var to = from.AddDays(1);
            query = query.Where(a => a.Slot!.StartsAt >= from && a.Slot.StartsAt < to);
        }
        if (!string.IsNullOrWhiteSpace(search))
        {
            var term = search.Trim().ToLower();
            query = query.Where(a =>
                a.Patient!.FullName.ToLower().Contains(term) ||
                a.Patient.Phone.Contains(term));
        }

        var total = await query.CountAsync(ct);
        var rows = await query
            .OrderBy(a => a.Slot!.StartsAt).ThenBy(a => a.Id)
            .Skip((page - 1) * pageSize).Take(pageSize)
            .ToListAsync(ct);
        var noteVersions = await db.VisitNotes.AsNoTracking()
            .Where(v => rows.Select(r => r.Id).Contains(v.AppointmentId))
            .ToDictionaryAsync(v => v.AppointmentId, v => v.Version, ct);
        var items = rows.Select(a => new AppointmentListItem(
            a.Id, a.PatientId, a.Patient?.FullName ?? string.Empty,
            a.Patient?.Phone ?? string.Empty,
            a.Slot?.DoctorId ?? Guid.Empty, a.Slot?.Doctor?.FullName ?? string.Empty,
            a.Slot?.Doctor?.Speciality ?? string.Empty,
            a.Slot?.StartsAt ?? default, a.Slot?.EndsAt ?? default,
            a.Status.ToString(),
            noteVersions.ContainsKey(a.Id),
            noteVersions.TryGetValue(a.Id, out var version) ? version : null)).ToList();
        return Ok(new PagedAppointments(items, total, page, pageSize,
            total == 0 ? 0 : (int)Math.Ceiling(total / (double)pageSize)));
    }

    /// <summary>Doctors for the filter dropdown; a Doctor sees only themselves.</summary>
    [HttpGet("doctors")]
    [Authorize(Policy = "CanViewNotes")]
    public async Task<ActionResult<IReadOnlyList<DoctorResponse>>> Doctors(CancellationToken ct)
    {
        var query = db.Doctors.AsNoTracking().Where(d => d.IsActive);
        if (User.IsInRole(nameof(UserRole.Doctor)))
        {
            if (DoctorClaimId is not { } ownDoctorId) return Forbid();
            query = query.Where(d => d.Id == ownDoctorId);
        }
        var doctors = await query.OrderBy(d => d.FullName).ToListAsync(ct);
        return Ok(doctors.Select(d => new DoctorResponse(d.Id, d.FullName, d.Speciality)).ToList());
    }


    /// <summary>Patient picker for booking/waitlist forms (Admin/Receptionist).</summary>
    [HttpGet("patients")]
    [Authorize(Policy = "CanBook")]
    public async Task<ActionResult<IReadOnlyList<PatientResponse>>> Patients(
        [FromQuery] string? search, CancellationToken ct)
    {
        var query = db.Patients.AsNoTracking().AsQueryable();
        if (!string.IsNullOrWhiteSpace(search))
        {
            var term = search.Trim().ToLower();
            query = query.Where(p =>
                p.FullName.ToLower().Contains(term) || p.Phone.Contains(term));
        }
        var patients = await query.OrderBy(p => p.FullName).Take(50).ToListAsync(ct);
        return Ok(patients.Select(p => new PatientResponse(p.Id, p.FullName, p.Phone)).ToList());
    }

    [HttpGet("slots")]
    [Authorize(Policy = "CanView")]
    public async Task<ActionResult<IReadOnlyList<SlotResponse>>> SearchSlots(
        [FromQuery] Guid? doctorId,
        [FromQuery] DateTimeOffset from,
        [FromQuery] DateTimeOffset to,
        CancellationToken ct)
    {
        var slots = await booking.SearchAvailableSlotsAsync(doctorId, from, to, ct);
        return Ok(slots.Select(SlotResponse.From).ToList());
    }

    [HttpPost("hold")]
    [Authorize(Policy = "CanBook")]
    public async Task<ActionResult<AppointmentResponse>> Hold(
        HoldAppointmentRequest request, CancellationToken ct)
    {
        try
        {
            var appointment = await booking.HoldAsync(
                new HoldRequest(request.SlotId, request.PatientId, Actor), ct);
            return CreatedAtAction(nameof(Hold), AppointmentResponse.From(appointment));
        }
        catch (BookingNotFoundException ex) { return NotFound(new { error = ex.Message }); }
        catch (BookingConflictException ex) { return Conflict(new { error = ex.Message }); }
    }

    [HttpPost("{id:guid}/confirm")]
    [Authorize(Policy = "CanBook")]
    public async Task<ActionResult<AppointmentResponse>> Confirm(
        Guid id, ConfirmAppointmentRequest request, CancellationToken ct)
    {
        try
        {
            var appointment = await booking.ConfirmAsync(
                new ConfirmRequest(id, request.IdempotencyKey, Actor), ct);
            return Ok(AppointmentResponse.From(appointment));
        }
        catch (BookingNotFoundException ex) { return NotFound(new { error = ex.Message }); }
        catch (BookingConflictException ex) { return Conflict(new { error = ex.Message }); }
    }

    [HttpPost("{id:guid}/cancel")]
    [Authorize(Policy = "CanViewNotes")]
    public async Task<ActionResult<BookingOutcomeResponse>> Cancel(Guid id, CancellationToken ct)
    {
        if (await DoctorOwnsAppointmentAsync(id, ct) == false) return Forbid();
        try
        {
            var outcome = await booking.CancelWithPromotionAsync(id, Actor, ct);
            return Ok(BookingOutcomeResponse.From(outcome));
        }
        catch (BookingNotFoundException ex) { return NotFound(new { error = ex.Message }); }
    }

    /// <summary>
    /// Reschedule a confirmed appointment to a new slot (conflict-safe,
    /// audited). Admin/Receptionist any; Doctor only own appointments and
    /// only onto their own slots. The freed slot is offered to the waitlist.
    /// </summary>
    [HttpPost("{id:guid}/reschedule")]
    [Authorize(Policy = "CanViewNotes")]
    public async Task<ActionResult<BookingOutcomeResponse>> Reschedule(
        Guid id, RescheduleAppointmentRequest request, CancellationToken ct)
    {
        if (await DoctorOwnsAppointmentAsync(id, ct) == false) return Forbid();
        if (User.IsInRole(nameof(UserRole.Doctor)))
        {
            var newSlotDoctor = await db.Slots.AsNoTracking()
                .Where(s => s.Id == request.NewSlotId)
                .Select(s => (Guid?)s.DoctorId).FirstOrDefaultAsync(ct);
            if (newSlotDoctor is not null && newSlotDoctor != DoctorClaimId) return Forbid();
        }
        try
        {
            var outcome = await booking.RescheduleAsync(
                new RescheduleRequest(id, request.NewSlotId, Actor), ct);
            return Ok(BookingOutcomeResponse.From(outcome));
        }
        catch (BookingNotFoundException ex) { return NotFound(new { error = ex.Message }); }
        catch (BookingConflictException ex) { return Conflict(new { error = ex.Message }); }
    }

    /// <summary>True/false for a Doctor; null when not a Doctor (no scoping).</summary>
    private async Task<bool?> DoctorOwnsAppointmentAsync(Guid appointmentId, CancellationToken ct)
    {
        if (!User.IsInRole(nameof(UserRole.Doctor))) return null;
        if (DoctorClaimId is not { } own) return false;
        return await db.Appointments.AsNoTracking()
            .AnyAsync(a => a.Id == appointmentId && a.Slot!.DoctorId == own, ct);
    }
}
