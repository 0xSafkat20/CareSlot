using System.Security.Claims;
using CareSlot.Api.Domain;
using CareSlot.Api.Dtos;
using CareSlot.Api.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace CareSlot.Api.Controllers;

/// <summary>
/// Waitlist: join/list/cancel/accept. Patient contact data, so Viewer is
/// excluded (CanViewNotes). Admin/Receptionist manage every doctor's list;
/// a Doctor only ever sees and acts on their own list (doctor_id claim),
/// whatever doctorId they pass.
/// </summary>
[ApiController]
[Route("api/[controller]")]
[Authorize(Policy = "CanViewNotes")]
public sealed class WaitlistController(BookingService booking) : ControllerBase
{
    private string Actor => User.FindFirstValue(ClaimTypes.Email) ?? "anonymous";
    private Guid? DoctorClaimId =>
        Guid.TryParse(User.FindFirstValue("doctor_id"), out var id) ? id : null;
    private bool IsDoctor => User.IsInRole(nameof(UserRole.Doctor));

    [HttpGet]
    public async Task<ActionResult<IReadOnlyList<WaitlistEntryResponse>>> List(
        [FromQuery] Guid? doctorId,
        [FromQuery] string? status,
        CancellationToken ct)
    {
        WaitlistStatus? statusFilter = null;
        if (!string.IsNullOrWhiteSpace(status))
        {
            if (!Enum.TryParse<WaitlistStatus>(status, ignoreCase: true, out var parsed))
                return BadRequest(new { error = $"Unknown status '{status}'." });
            statusFilter = parsed;
        }
        if (IsDoctor)
        {
            if (DoctorClaimId is not { } own) return Forbid();
            doctorId = own; // doctor scope wins over any filter they pass
        }
        var entries = await booking.ListWaitlistAsync(doctorId, ct);
        return Ok(entries
            .Where(w => statusFilter is null || w.Status == statusFilter)
            .Select(WaitlistEntryResponse.From).ToList());
    }

    [HttpPost]
    public async Task<ActionResult<WaitlistEntryResponse>> Join(
        Dtos.JoinWaitlistRequest request, CancellationToken ct)
    {
        if (IsDoctor && DoctorClaimId != request.DoctorId) return Forbid();
        if (request.Note is { Length: > 500 })
            return BadRequest(new { error = "Note must be 500 characters or fewer." });
        try
        {
            var entry = await booking.JoinWaitlistAsync(new Services.JoinWaitlistRequest(
                request.PatientId, request.DoctorId, request.PreferredDate,
                request.Note, Actor), ct);
            return CreatedAtAction(nameof(List), WaitlistEntryResponse.From(entry));
        }
        catch (BookingNotFoundException ex) { return NotFound(new { error = ex.Message }); }
        catch (BookingConflictException ex) { return Conflict(new { error = ex.Message }); }
    }

    [HttpPost("{id:guid}/cancel")]
    public async Task<ActionResult<WaitlistEntryResponse>> Cancel(Guid id, CancellationToken ct)
    {
        try
        {
            if (await DoctorScopeViolationAsync(id, ct)) return Forbid();
            var entry = await booking.CancelWaitlistAsync(id, Actor, ct);
            return Ok(WaitlistEntryResponse.From(entry));
        }
        catch (BookingNotFoundException ex) { return NotFound(new { error = ex.Message }); }
    }

    [HttpPost("{id:guid}/accept")]
    public async Task<ActionResult<BookingOutcomeResponse>> Accept(Guid id, CancellationToken ct)
    {
        try
        {
            if (await DoctorScopeViolationAsync(id, ct)) return Forbid();
            var outcome = await booking.AcceptWaitlistOfferAsync(id, Actor, ct);
            return Ok(BookingOutcomeResponse.From(outcome));
        }
        catch (BookingNotFoundException ex) { return NotFound(new { error = ex.Message }); }
        catch (BookingConflictException ex) { return Conflict(new { error = ex.Message }); }
    }

    private async Task<bool> DoctorScopeViolationAsync(Guid entryId, CancellationToken ct)
    {
        if (!IsDoctor) return false;
        if (DoctorClaimId is not { } own) return true;
        var entries = await booking.ListWaitlistAsync(own, ct);
        return entries.All(w => w.Id != entryId);
    }
}
