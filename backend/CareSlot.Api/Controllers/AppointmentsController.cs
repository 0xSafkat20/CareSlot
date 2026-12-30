using System.Security.Claims;
using CareSlot.Api.Dtos;
using CareSlot.Api.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace CareSlot.Api.Controllers;

[ApiController]
[Route("api/[controller]")]
public sealed class AppointmentsController(BookingService booking) : ControllerBase
{
    private string Actor => User.FindFirstValue(ClaimTypes.Email) ?? "anonymous";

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
    [Authorize(Policy = "CanBook")]
    public async Task<ActionResult<AppointmentResponse>> Cancel(Guid id, CancellationToken ct)
    {
        try
        {
            var appointment = await booking.CancelAsync(id, Actor, ct);
            return Ok(AppointmentResponse.From(appointment));
        }
        catch (BookingNotFoundException ex) { return NotFound(new { error = ex.Message }); }
    }
}
