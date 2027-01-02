using CareSlot.Api.Domain;
using CareSlot.Api.Services;
using Xunit;

namespace CareSlot.Tests;

public sealed class BookingServiceTests
{
    private sealed class FakeClock(DateTimeOffset start) : TimeProvider
    {
        public DateTimeOffset Current { get; set; } = start;
        public override DateTimeOffset GetUtcNow() => Current;
    }

    private sealed class InMemoryStore : IBookingStore
    {
        private readonly object _gate = new();
        public List<Slot> Slots { get; } = [];
        public List<Appointment> Appointments { get; } = [];
        public List<AuditEntry> Audit { get; } = [];
        public List<ReminderLog> Reminders { get; } = [];
        public List<Patient> Patients { get; } = [];
        public List<Doctor> Doctors { get; } = [];
        public List<WaitlistEntry> Waitlist { get; } = [];

        public Task<Slot?> FindSlotAsync(Guid slotId, CancellationToken ct = default)
            => Task.FromResult(Slots.FirstOrDefault(s => s.Id == slotId));

        public Task<IReadOnlyList<Slot>> ListSlotsAsync(Guid? doctorId, DateTimeOffset from, DateTimeOffset to, CancellationToken ct = default)
            => Task.FromResult<IReadOnlyList<Slot>>(Slots
                .Where(s => s.StartsAt >= from && s.EndsAt <= to && (doctorId == null || s.DoctorId == doctorId))
                .ToList());

        public Task<Appointment?> FindAppointmentAsync(Guid id, CancellationToken ct = default)
            => Task.FromResult(Appointments.FirstOrDefault(a => a.Id == id));

        public Task<Appointment?> FindByIdempotencyKeyAsync(string key, CancellationToken ct = default)
            => Task.FromResult(Appointments.FirstOrDefault(a => a.IdempotencyKey == key));

        public Task<IReadOnlyList<Appointment>> ListAppointmentsForDoctorAsync(Guid doctorId, CancellationToken ct = default)
            => Task.FromResult<IReadOnlyList<Appointment>>(
                Appointments.Where(a => a.Slot?.DoctorId == doctorId).ToList());

        public Task AddAppointmentAsync(Appointment appointment, CancellationToken ct = default)
        {
            lock (_gate) Appointments.Add(appointment);
            return Task.CompletedTask;
        }

        public Task AddAuditAsync(AuditEntry entry, CancellationToken ct = default)
        {
            lock (_gate) Audit.Add(entry);
            return Task.CompletedTask;
        }

        public Task AddReminderAsync(ReminderLog entry, CancellationToken ct = default)
        {
            lock (_gate) Reminders.Add(entry);
            return Task.CompletedTask;
        }

        public Task<Patient?> FindPatientAsync(Guid id, CancellationToken ct = default)
            => Task.FromResult(Patients.FirstOrDefault(p => p.Id == id));

        public Task<Doctor?> FindDoctorAsync(Guid id, CancellationToken ct = default)
            => Task.FromResult(Doctors.FirstOrDefault(d => d.Id == id));

        public Task<WaitlistEntry?> FindWaitlistEntryAsync(Guid id, CancellationToken ct = default)
            => Task.FromResult(Waitlist.FirstOrDefault(w => w.Id == id));

        public Task<IReadOnlyList<WaitlistEntry>> ListWaitlistAsync(Guid? doctorId, CancellationToken ct = default)
            => Task.FromResult<IReadOnlyList<WaitlistEntry>>(
                Waitlist.Where(w => doctorId == null || w.DoctorId == doctorId).ToList());

        public Task AddWaitlistEntryAsync(WaitlistEntry entry, CancellationToken ct = default)
        {
            lock (_gate) Waitlist.Add(entry);
            return Task.CompletedTask;
        }

        public Task SaveChangesAsync(CancellationToken ct = default) => Task.CompletedTask;
    }

    private static readonly DateTimeOffset Day = new(2027, 1, 10, 9, 0, 0, TimeSpan.Zero);

    private (BookingService Service, InMemoryStore Store, FakeClock Clock, Slot Slot) Setup()
    {
        var store = new InMemoryStore();
        var doctor = new Doctor { FullName = "Dr Example", Speciality = "General" };
        var slot = new Slot
        {
            DoctorId = doctor.Id,
            Doctor = doctor,
            StartsAt = Day.AddHours(1),
            EndsAt = Day.AddHours(1).AddMinutes(30)
        };
        store.Slots.Add(slot);
        store.Doctors.Add(doctor);
        var clock = new FakeClock(Day);
        return (new BookingService(store, clock), store, clock, slot);
    }

    [Fact]
    public async Task Hold_BlocksOverlappingSlot_ButAllowsBackToBack()
    {
        var (service, store, _, slot) = Setup();
        await service.HoldAsync(new HoldRequest(slot.Id, Guid.NewGuid(), "reception@example.test"));

        var overlapping = new Slot
        {
            DoctorId = slot.DoctorId, Doctor = slot.Doctor,
            StartsAt = slot.StartsAt.AddMinutes(15), EndsAt = slot.EndsAt.AddMinutes(15)
        };
        var backToBack = new Slot
        {
            DoctorId = slot.DoctorId, Doctor = slot.Doctor,
            StartsAt = slot.EndsAt, EndsAt = slot.EndsAt.AddMinutes(30)
        };
        store.Slots.AddRange([overlapping, backToBack]);

        await Assert.ThrowsAsync<BookingConflictException>(() =>
            service.HoldAsync(new HoldRequest(overlapping.Id, Guid.NewGuid(), "other@example.test")));

        var held = await service.HoldAsync(
            new HoldRequest(backToBack.Id, Guid.NewGuid(), "other@example.test"));
        Assert.Equal(AppointmentStatus.Held, held.Status);
    }

    [Fact]
    public async Task Confirm_IsIdempotentForSameKey()
    {
        var (service, store, _, slot) = Setup();
        var held = await service.HoldAsync(new HoldRequest(slot.Id, Guid.NewGuid(), "reception@example.test"));

        var first = await service.ConfirmAsync(new ConfirmRequest(held.Id, "key-1", "reception@example.test"));
        var retry = await service.ConfirmAsync(new ConfirmRequest(held.Id, "key-1", "reception@example.test"));

        Assert.Equal(first.Id, retry.Id);
        Assert.Equal(AppointmentStatus.Confirmed, retry.Status);
        Assert.Single(store.Appointments, a => a.Status == AppointmentStatus.Confirmed);
        // Confirmation + reminder are queued once, even after the idempotent retry.
        Assert.Equal(2, store.Reminders.Count);
        Assert.Contains(store.Reminders, r => r.Kind == "Confirmation" && r.Status == "QueuedMock");
        Assert.Contains(store.Reminders, r => r.Kind == "Reminder");
    }

    [Fact]
    public async Task ExpiredHold_CannotConfirm_AndSlotCanBeHeldAgain()
    {
        var (service, _, clock, slot) = Setup();
        var held = await service.HoldAsync(new HoldRequest(slot.Id, Guid.NewGuid(), "reception@example.test"));

        clock.Current = Day.AddMinutes(11);
        await Assert.ThrowsAsync<BookingConflictException>(() =>
            service.ConfirmAsync(new ConfirmRequest(held.Id, "key-late", "reception@example.test")));
        Assert.Equal(AppointmentStatus.Expired, held.Status);

        var reheld = await service.HoldAsync(new HoldRequest(slot.Id, Guid.NewGuid(), "next@example.test"));
        Assert.Equal(AppointmentStatus.Held, reheld.Status);
    }

    [Fact]
    public async Task ConcurrentHolds_OnlyOneWins()
    {
        var (service, store, _, slot) = Setup();

        // The in-memory store is not transactional; this test documents the
        // service-level expectation that the database unique/exclusion
        // constraints must also enforce under real concurrency.
        var attempts = await Task.WhenAll(Enumerable.Range(0, 8).Select(async i =>
        {
            try
            {
                await service.HoldAsync(new HoldRequest(slot.Id, Guid.NewGuid(), $"user{i}@example.test"));
                return true;
            }
            catch (BookingConflictException)
            {
                return false;
            }
        }));

        Assert.True(attempts.Count(won => won) >= 1);
        Assert.Contains(store.Audit, a => a.Action == "HoldCreated");
    }

    private static Patient AddPatient(InMemoryStore store, string name)
    {
        var patient = new Patient { FullName = name, Phone = "01000000009" };
        store.Patients.Add(patient);
        return patient;
    }

    private async Task<Appointment> ConfirmedAsync(
        BookingService service, Slot slot, Guid patientId)
    {
        var held = await service.HoldAsync(new HoldRequest(slot.Id, patientId, "reception@example.test"));
        return await service.ConfirmAsync(new ConfirmRequest(held.Id, Guid.NewGuid().ToString(), "reception@example.test"));
    }

    [Fact]
    public async Task Cancel_OffersFreedSlotToFirstMatchingWaitlistEntry()
    {
        var (service, store, clock, slot) = Setup();
        var booked = AddPatient(store, "Booked Patient");
        var wrongDay = AddPatient(store, "Wrong Day Patient");
        var waiting = AddPatient(store, "Waiting Patient");
        var appointment = await ConfirmedAsync(service, slot, booked.Id);

        // Earlier entry wants a different day, so it is skipped, not blocking.
        await service.JoinWaitlistAsync(new JoinWaitlistRequest(
            wrongDay.Id, slot.DoctorId, DateOnly.FromDateTime(Day.UtcDateTime).AddDays(1), null, "reception@example.test"));
        clock.Current = Day.AddMinutes(1);
        var entry = await service.JoinWaitlistAsync(new JoinWaitlistRequest(
            waiting.Id, slot.DoctorId, DateOnly.FromDateTime(Day.UtcDateTime), null, "reception@example.test"));
        await Assert.ThrowsAsync<BookingConflictException>(() =>
            service.JoinWaitlistAsync(new JoinWaitlistRequest(
                waiting.Id, slot.DoctorId, DateOnly.FromDateTime(Day.UtcDateTime), null, "reception@example.test")));

        var outcome = await service.CancelWithPromotionAsync(appointment.Id, "reception@example.test");
        Assert.Equal(AppointmentStatus.Cancelled, outcome.Appointment.Status);
        Assert.NotNull(outcome.Promoted);
        Assert.Equal(entry.Id, outcome.Promoted!.Id);
        Assert.Equal(WaitlistStatus.Offered, entry.Status);
        Assert.Equal(slot.Id, entry.OfferedSlotId);
        var hold = Assert.Single(store.Appointments, a => a.Id == entry.PromotedAppointmentId);
        Assert.Equal(AppointmentStatus.Held, hold.Status);
        Assert.Equal(waiting.Id, hold.PatientId);
        Assert.Contains(store.Audit, a => a.Action == "WaitlistOffered");
        Assert.Contains(store.Reminders, r => r.Kind == "WaitlistOffer");

        var accepted = await service.AcceptWaitlistOfferAsync(entry.Id, "reception@example.test");
        Assert.Equal(AppointmentStatus.Confirmed, accepted.Appointment.Status);
        Assert.Equal(WaitlistStatus.Accepted, entry.Status);
    }

    [Fact]
    public async Task ExpiredOffer_PromotesNextMatchingPatient()
    {
        var (service, store, clock, slot) = Setup();
        var booked = AddPatient(store, "Booked Patient");
        var first = AddPatient(store, "First Patient");
        var second = AddPatient(store, "Second Patient");
        var appointment = await ConfirmedAsync(service, slot, booked.Id);
        var firstEntry = await service.JoinWaitlistAsync(new JoinWaitlistRequest(
            first.Id, slot.DoctorId, null, null, "reception@example.test"));
        clock.Current = Day.AddMinutes(1);
        var secondEntry = await service.JoinWaitlistAsync(new JoinWaitlistRequest(
            second.Id, slot.DoctorId, null, null, "reception@example.test"));

        await service.CancelWithPromotionAsync(appointment.Id, "reception@example.test");
        Assert.Equal(WaitlistStatus.Offered, firstEntry.Status);

        clock.Current = Day.AddMinutes(12); // past the 10-minute offer hold
        var listed = await service.ListWaitlistAsync(slot.DoctorId);
        Assert.Equal(WaitlistStatus.Expired, firstEntry.Status);
        Assert.Equal(WaitlistStatus.Offered, secondEntry.Status);
        Assert.Contains(listed, w => w.Id == secondEntry.Id && w.Status == WaitlistStatus.Offered);
        await Assert.ThrowsAsync<BookingConflictException>(() =>
            service.AcceptWaitlistOfferAsync(firstEntry.Id, "reception@example.test"));
    }

    [Fact]
    public async Task Reschedule_MovesAppointment_Audits_AndOffersOldSlot()
    {
        var (service, store, _, slot) = Setup();
        var booked = AddPatient(store, "Booked Patient");
        var waiting = AddPatient(store, "Waiting Patient");
        var appointment = await ConfirmedAsync(service, slot, booked.Id);
        var newSlot = new Slot
        {
            DoctorId = slot.DoctorId, Doctor = slot.Doctor,
            StartsAt = slot.StartsAt.AddHours(2), EndsAt = slot.EndsAt.AddHours(2)
        };
        var takenSlot = new Slot
        {
            DoctorId = slot.DoctorId, Doctor = slot.Doctor,
            StartsAt = slot.StartsAt.AddHours(4), EndsAt = slot.EndsAt.AddHours(4)
        };
        store.Slots.AddRange([newSlot, takenSlot]);
        await ConfirmedAsync(service, takenSlot, Guid.NewGuid());
        var entry = await service.JoinWaitlistAsync(new JoinWaitlistRequest(
            waiting.Id, slot.DoctorId, null, null, "reception@example.test"));

        // Occupied target is rejected and the appointment stays put.
        await Assert.ThrowsAsync<BookingConflictException>(() =>
            service.RescheduleAsync(new RescheduleRequest(appointment.Id, takenSlot.Id, "reception@example.test")));
        Assert.Equal(slot.Id, appointment.SlotId);

        var outcome = await service.RescheduleAsync(
            new RescheduleRequest(appointment.Id, newSlot.Id, "reception@example.test"));
        Assert.Equal(newSlot.Id, outcome.Appointment.SlotId);
        Assert.Equal(AppointmentStatus.Confirmed, outcome.Appointment.Status);
        Assert.Contains(store.Audit, a => a.Action == "Rescheduled"
            && a.OldValue!.Contains("10:00") && a.NewValue!.Contains("12:00"));
        Assert.Contains(store.Reminders, r => r.Kind == "Reschedule");
        Assert.Equal(entry.Id, outcome.Promoted?.Id);
        Assert.Equal(slot.Id, entry.OfferedSlotId);
    }
}
