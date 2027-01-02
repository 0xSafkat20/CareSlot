namespace CareSlot.Api.Domain;

public enum AppointmentStatus
{
    Held,
    Confirmed,
    Cancelled,
    Expired,
    Completed,
    NoShow
}

public enum WaitlistStatus
{
    Waiting,
    Offered,
    Accepted,
    Cancelled,
    Expired
}

public enum UserRole
{
    Admin,
    Receptionist,
    Doctor,
    Viewer
}

public sealed class Patient
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public string FullName { get; set; } = string.Empty;
    public string Phone { get; set; } = string.Empty;
    public DateOnly? DateOfBirth { get; set; }
    public DateTimeOffset CreatedAt { get; set; } = DateTimeOffset.UtcNow;
}

public sealed class Doctor
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public string FullName { get; set; } = string.Empty;
    public string Speciality { get; set; } = string.Empty;
    public bool IsActive { get; set; } = true;
}

public sealed class Slot
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid DoctorId { get; set; }
    public Doctor? Doctor { get; set; }
    public DateTimeOffset StartsAt { get; set; }
    public DateTimeOffset EndsAt { get; set; }

    public bool Overlaps(DateTimeOffset start, DateTimeOffset end)
        => StartsAt < end && start < EndsAt;
}

public sealed class Appointment
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid SlotId { get; set; }
    public Slot? Slot { get; set; }
    public Guid PatientId { get; set; }
    public Patient? Patient { get; set; }
    public AppointmentStatus Status { get; set; } = AppointmentStatus.Held;
    public DateTimeOffset? HoldExpiresAt { get; set; }
    public string? IdempotencyKey { get; set; }
    public string CreatedBy { get; set; } = string.Empty;
    public DateTimeOffset CreatedAt { get; set; } = DateTimeOffset.UtcNow;
    public DateTimeOffset UpdatedAt { get; set; } = DateTimeOffset.UtcNow;

    public bool IsActiveHold(DateTimeOffset now)
        => Status == AppointmentStatus.Held && HoldExpiresAt is { } expiry && expiry > now;

    public bool BlocksSlot(DateTimeOffset now)
        => Status == AppointmentStatus.Confirmed || IsActiveHold(now);
}

public sealed class AppUser
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public string Email { get; set; } = string.Empty;
    public string DisplayName { get; set; } = string.Empty;
    public string PasswordHash { get; set; } = string.Empty;
    public UserRole Role { get; set; } = UserRole.Viewer;
    public Guid? DoctorId { get; set; }
}

/// <summary>
/// Mock booking message log. No real SMS/email is sent; confirming an
/// appointment queues a confirmation and a reminder row here so the flow can
/// be inspected in the UI and swapped for a real provider later.
/// </summary>
public sealed class ReminderLog
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid AppointmentId { get; set; }
    public Appointment? Appointment { get; set; }
    public string Channel { get; set; } = "MockSms";
    public string Kind { get; set; } = string.Empty; // Confirmation | Reminder | Cancellation
    public string Recipient { get; set; } = string.Empty;
    public string Message { get; set; } = string.Empty;
    public string Status { get; set; } = "QueuedMock";
    public DateTimeOffset ScheduledFor { get; set; }
    public DateTimeOffset CreatedAt { get; set; } = DateTimeOffset.UtcNow;
}

public sealed class AuditEntry
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public string EntityType { get; set; } = string.Empty;
    public Guid EntityId { get; set; }
    public string Action { get; set; } = string.Empty;
    public string Actor { get; set; } = string.Empty;
    public string? OldValue { get; set; }
    public string? NewValue { get; set; }
    public DateTimeOffset CreatedAt { get; set; } = DateTimeOffset.UtcNow;
}

/// <summary>
/// One structured visit note per appointment. Every edit increments
/// <see cref="Version"/> and writes an AuditEntry with old/new values, so the
/// full version history is reconstructable from the audit trail.
/// Synthetic data only; not a medical record system.
/// </summary>
public sealed class VisitNote
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid AppointmentId { get; set; }
    public Appointment? Appointment { get; set; }
    public string Summary { get; set; } = string.Empty;
    public string? Plan { get; set; }
    public int Version { get; set; } = 1;
    public string AuthorEmail { get; set; } = string.Empty;
    public DateTimeOffset CreatedAt { get; set; } = DateTimeOffset.UtcNow;
    public DateTimeOffset UpdatedAt { get; set; } = DateTimeOffset.UtcNow;
}

/// <summary>
/// A patient waiting for a slot with a doctor (optionally on one preferred
/// date). When a matching confirmed appointment is cancelled or rescheduled
/// away, the earliest Waiting entry is Offered the freed slot: a Held
/// appointment reserves it for the normal 10-minute hold window, and the
/// entry must be accepted before OfferExpiresAt or it expires and the next
/// matching entry is offered. Synthetic data only.
/// </summary>
public sealed class WaitlistEntry
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid PatientId { get; set; }
    public Patient? Patient { get; set; }
    public Guid DoctorId { get; set; }
    public Doctor? Doctor { get; set; }
    public DateOnly? PreferredDate { get; set; }
    public string? Note { get; set; }
    public WaitlistStatus Status { get; set; } = WaitlistStatus.Waiting;
    public Guid? OfferedSlotId { get; set; }
    public Slot? OfferedSlot { get; set; }
    public Guid? PromotedAppointmentId { get; set; }
    public DateTimeOffset? OfferExpiresAt { get; set; }
    public string CreatedBy { get; set; } = string.Empty;
    public DateTimeOffset CreatedAt { get; set; } = DateTimeOffset.UtcNow;
    public DateTimeOffset UpdatedAt { get; set; } = DateTimeOffset.UtcNow;
}
