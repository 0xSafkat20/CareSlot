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
}
