using CareSlot.Api.Domain;

namespace CareSlot.Api.Dtos;

public sealed record HoldAppointmentRequest(Guid SlotId, Guid PatientId);
public sealed record ConfirmAppointmentRequest(string IdempotencyKey);

public sealed record SlotResponse(
    Guid Id, Guid DoctorId, string DoctorName, string Speciality,
    DateTimeOffset StartsAt, DateTimeOffset EndsAt)
{
    public static SlotResponse From(Slot slot) => new(
        slot.Id, slot.DoctorId, slot.Doctor?.FullName ?? string.Empty,
        slot.Doctor?.Speciality ?? string.Empty, slot.StartsAt, slot.EndsAt);
}

public sealed record AppointmentResponse(
    Guid Id, Guid SlotId, Guid PatientId, string Status,
    DateTimeOffset? HoldExpiresAt, DateTimeOffset CreatedAt)
{
    public static AppointmentResponse From(Appointment a) => new(
        a.Id, a.SlotId, a.PatientId, a.Status.ToString(), a.HoldExpiresAt, a.CreatedAt);
}

public sealed record DoctorResponse(Guid Id, string FullName, string Speciality);

/// <summary>One row of the appointments list (patient + doctor + slot joined).</summary>
public sealed record AppointmentListItem(
    Guid Id, Guid PatientId, string PatientName, string PatientPhone,
    Guid DoctorId, string DoctorName, string Speciality,
    DateTimeOffset StartsAt, DateTimeOffset EndsAt, string Status,
    bool HasVisitNote, int? VisitNoteVersion);

public sealed record PagedAppointments(
    IReadOnlyList<AppointmentListItem> Items, int Total, int Page,
    int PageSize, int TotalPages);

public sealed record RescheduleAppointmentRequest(Guid NewSlotId);
public sealed record JoinWaitlistRequest(
    Guid PatientId, Guid DoctorId, DateOnly? PreferredDate, string? Note);

public sealed record PatientResponse(Guid Id, string FullName, string Phone);

/// <summary>Waitlist row with patient/doctor joined; Offered* set only while offered/accepted.</summary>
public sealed record WaitlistEntryResponse(
    Guid Id, Guid PatientId, string PatientName, string PatientPhone,
    Guid DoctorId, string DoctorName, string Speciality,
    DateOnly? PreferredDate, string? Note, string Status,
    Guid? OfferedSlotId, DateTimeOffset? OfferedStartsAt,
    Guid? PromotedAppointmentId, DateTimeOffset? OfferExpiresAt,
    DateTimeOffset CreatedAt)
{
    public static WaitlistEntryResponse From(WaitlistEntry w) => new(
        w.Id, w.PatientId, w.Patient?.FullName ?? string.Empty,
        w.Patient?.Phone ?? string.Empty,
        w.DoctorId, w.Doctor?.FullName ?? string.Empty,
        w.Doctor?.Speciality ?? string.Empty,
        w.PreferredDate, w.Note, w.Status.ToString(),
        w.OfferedSlotId, w.OfferedSlot?.StartsAt,
        w.PromotedAppointmentId, w.OfferExpiresAt, w.CreatedAt);
}

/// <summary>
/// Result of cancel/reschedule/accept: the appointment plus the waitlist
/// entry that was offered the freed slot (null when nobody was waiting).
/// </summary>
public sealed record BookingOutcomeResponse(
    AppointmentResponse Appointment, WaitlistEntryResponse? PromotedWaitlist)
{
    public static BookingOutcomeResponse From(Services.BookingOutcome outcome) => new(
        AppointmentResponse.From(outcome.Appointment),
        outcome.Promoted is null ? null : WaitlistEntryResponse.From(outcome.Promoted));
}
