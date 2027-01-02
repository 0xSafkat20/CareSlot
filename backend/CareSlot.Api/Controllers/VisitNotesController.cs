using System.Security.Claims;
using CareSlot.Api.Data;
using CareSlot.Api.Domain;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace CareSlot.Api.Controllers;

public sealed record VisitNoteRequest(string Summary, string? Plan);
public sealed record VisitNoteResponse(Guid Id, Guid AppointmentId, string Summary,
    string? Plan, int Version, string AuthorEmail,
    DateTimeOffset CreatedAt, DateTimeOffset UpdatedAt);
public sealed record VisitNoteHistoryResponse(int Version, string Action, string Actor,
    string? OldValue, string? NewValue, DateTimeOffset CreatedAt);

/// <summary>
/// Structured visit note per appointment with versioned audit history.
/// RBAC: Admin/Receptionist/Doctor may read (Viewer may not); only Admin and
/// the appointment's own Doctor may write. Every create/edit writes an
/// AuditEntry (VisitNoteCreated / VisitNoteUpdated) with old and new values.
/// Synthetic data only.
/// </summary>
[ApiController]
[Route("api/appointments/{appointmentId:guid}/visit-note")]
public sealed class VisitNotesController(CareSlotDbContext db) : ControllerBase
{
    private string Actor => User.FindFirstValue(ClaimTypes.Email) ?? "anonymous";
    private bool IsAdmin => User.IsInRole(nameof(UserRole.Admin));
    private Guid? DoctorId =>
        Guid.TryParse(User.FindFirstValue("doctor_id"), out var id) ? id : null;

    private static VisitNoteResponse From(VisitNote v) => new(
        v.Id, v.AppointmentId, v.Summary, v.Plan, v.Version,
        v.AuthorEmail, v.CreatedAt, v.UpdatedAt);

    private static string Snapshot(VisitNote v) =>
        $"v{v.Version} summary: {v.Summary} | plan: {v.Plan ?? "-"}";

    private async Task<Appointment?> LoadAppointmentAsync(Guid id, CancellationToken ct) =>
        await db.Appointments.Include(a => a.Slot)
            .FirstOrDefaultAsync(a => a.Id == id, ct);

    /// <summary>Doctors may only touch notes for their own appointments.</summary>
    private bool DoctorOwns(Appointment appointment) =>
        IsAdmin || (DoctorId is { } doctorId && appointment.Slot?.DoctorId == doctorId);

    [HttpGet]
    [Authorize(Policy = "CanViewNotes")]
    public async Task<ActionResult<VisitNoteResponse>> Get(Guid appointmentId, CancellationToken ct)
    {
        var appointment = await LoadAppointmentAsync(appointmentId, ct);
        if (appointment is null) return NotFound(new { error = "Appointment not found." });
        // Receptionist/Admin read any; a Doctor reads only own appointments.
        if (User.IsInRole(nameof(UserRole.Doctor)) && !DoctorOwns(appointment))
            return Forbid();
        var note = await db.VisitNotes.AsNoTracking()
            .FirstOrDefaultAsync(v => v.AppointmentId == appointmentId, ct);
        return note is null
            ? NotFound(new { error = "No visit note for this appointment yet." })
            : Ok(From(note));
    }

    [HttpPut]
    [Authorize(Policy = "CanWriteNotes")]
    public async Task<ActionResult<VisitNoteResponse>> Put(
        Guid appointmentId, VisitNoteRequest request, CancellationToken ct)
    {
        var summary = request.Summary?.Trim() ?? string.Empty;
        var plan = string.IsNullOrWhiteSpace(request.Plan) ? null : request.Plan.Trim();
        if (summary.Length is 0 or > 2000 || plan?.Length > 2000)
            return BadRequest(new { error = "Summary is required (max 2000 chars); plan max 2000 chars." });

        var appointment = await LoadAppointmentAsync(appointmentId, ct);
        if (appointment is null) return NotFound(new { error = "Appointment not found." });
        if (!DoctorOwns(appointment)) return Forbid();
        if (appointment.Status is not (AppointmentStatus.Confirmed or AppointmentStatus.Completed))
            return Conflict(new { error = "Visit notes need a confirmed or completed appointment." });

        var note = await db.VisitNotes
            .FirstOrDefaultAsync(v => v.AppointmentId == appointmentId, ct);
        var now = DateTimeOffset.UtcNow;
        string action;
        string? oldValue;
        if (note is null)
        {
            note = new VisitNote
            {
                AppointmentId = appointmentId,
                Summary = summary,
                Plan = plan,
                Version = 1,
                AuthorEmail = Actor,
                CreatedAt = now,
                UpdatedAt = now,
            };
            db.VisitNotes.Add(note);
            action = "VisitNoteCreated";
            oldValue = null;
        }
        else
        {
            oldValue = Snapshot(note);
            note.Summary = summary;
            note.Plan = plan;
            note.Version++;
            note.AuthorEmail = Actor;
            note.UpdatedAt = now;
            action = "VisitNoteUpdated";
        }

        db.AuditEntries.Add(new AuditEntry
        {
            EntityType = nameof(VisitNote),
            EntityId = note.Id,
            Action = action,
            Actor = Actor,
            OldValue = oldValue,
            NewValue = Snapshot(note),
            CreatedAt = now,
        });
        await db.SaveChangesAsync(ct);
        return Ok(From(note));
    }

    [HttpGet("history")]
    [Authorize(Policy = "CanViewNotes")]
    public async Task<ActionResult<IReadOnlyList<VisitNoteHistoryResponse>>> History(
        Guid appointmentId, CancellationToken ct)
    {
        var appointment = await LoadAppointmentAsync(appointmentId, ct);
        if (appointment is null) return NotFound(new { error = "Appointment not found." });
        if (User.IsInRole(nameof(UserRole.Doctor)) && !DoctorOwns(appointment))
            return Forbid();
        var note = await db.VisitNotes.AsNoTracking()
            .FirstOrDefaultAsync(v => v.AppointmentId == appointmentId, ct);
        if (note is null) return Ok(new List<VisitNoteHistoryResponse>());
        var rows = await db.AuditEntries.AsNoTracking()
            .Where(a => a.EntityType == nameof(VisitNote) && a.EntityId == note.Id)
            .OrderBy(a => a.CreatedAt).ToListAsync(ct);
        return Ok(rows.Select((a, i) => new VisitNoteHistoryResponse(
            i + 1, a.Action, a.Actor, a.OldValue, a.NewValue, a.CreatedAt)).ToList());
    }
}
