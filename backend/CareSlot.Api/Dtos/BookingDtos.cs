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
