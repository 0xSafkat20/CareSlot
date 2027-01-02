using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using CareSlot.Api.Data;
using CareSlot.Api.Domain;
using CareSlot.Api.Services;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace CareSlot.Tests;

/// <summary>
/// End-to-end API tests through WebApplicationFactory with an in-memory
/// database seeded with the same synthetic demo users as database/seed.sql.
/// </summary>
public sealed class ApiIntegrationTests : IClassFixture<ApiIntegrationTests.Factory>
{
    public sealed class Factory : WebApplicationFactory<Program>
    {
        // One database identity per Factory instance, created once here.
        // It must NOT be generated inside the AddDbContext options lambda:
        // that lambda runs for every DbContext, so each context (seed,
        // then each request) got a different in-memory database and login
        // queried an empty store (401). The shared InMemoryDatabaseRoot
        // also pins the same store across the seed provider built below
        // and the real host's provider, while staying unique per factory.
        private readonly string _dbName = $"careslot-tests-{Guid.NewGuid()}";
        private readonly InMemoryDatabaseRoot _dbRoot = new();

        protected override void ConfigureWebHost(IWebHostBuilder builder)
        {
            builder.UseSetting("Jwt:Key", "integration-test-key-at-least-32-characters-long!");
            builder.ConfigureServices(services =>
            {
                var descriptor = services.SingleOrDefault(
                    d => d.ServiceType == typeof(DbContextOptions<CareSlotDbContext>));
                if (descriptor is not null) services.Remove(descriptor);
                // Unique database per Factory instance: ApiIntegrationTests and
                // VisitNoteRbacTests each create their own Factory (in parallel),
                // and EF's in-memory store is shared by name across hosts.
                // Sharing one name let both factories seed duplicate users, so
                // login could return the other factory's doctor user whose
                // DoctorId did not match this factory's own appointment slot
                // (Doctor_writes_own_note -> 403 Forbidden).
                services.AddDbContext<CareSlotDbContext>(o =>
                    o.UseInMemoryDatabase(_dbName, _dbRoot));
                using var scope = services.BuildServiceProvider().CreateScope();
                var db = scope.ServiceProvider.GetRequiredService<CareSlotDbContext>();
                db.Database.EnsureCreated();
                if (!db.Users.Any())
                {
                    var doctor = new Doctor { FullName = "Dr Example Rahman", Speciality = "General Medicine" };
                    var otherDoctor = new Doctor { FullName = "Dr Example Other", Speciality = "Cardiology" };
                    var patient = new Patient { FullName = "Example Patient One", Phone = "01000000001" };
                    var patientTwo = new Patient { FullName = "Example Patient Two", Phone = "01000000002" };
                    var start = DateTimeOffset.UtcNow.AddDays(1);
                    string Hash() => PasswordHasher.Hash("CareSlotDemo123!");
                    db.Users.AddRange(
                        new AppUser { Email = "admin@example.test", DisplayName = "Example Admin", PasswordHash = Hash(), Role = UserRole.Admin },
                        new AppUser { Email = "reception@example.test", DisplayName = "Example Receptionist", PasswordHash = Hash(), Role = UserRole.Receptionist },
                        new AppUser { Email = "doctor@example.test", DisplayName = "Dr Example Rahman", PasswordHash = Hash(), Role = UserRole.Doctor, DoctorId = doctor.Id },
                        new AppUser { Email = "viewer@example.test", DisplayName = "Example Viewer", PasswordHash = Hash(), Role = UserRole.Viewer });
                    var ownSlot = new Slot { DoctorId = doctor.Id, StartsAt = start, EndsAt = start.AddMinutes(30) };
                    var otherSlot = new Slot { DoctorId = otherDoctor.Id, StartsAt = start, EndsAt = start.AddMinutes(30) };
                    var ownAppointment = new Appointment { SlotId = ownSlot.Id, PatientId = patient.Id, Status = AppointmentStatus.Confirmed, CreatedBy = "seed" };
                    var otherAppointment = new Appointment { SlotId = otherSlot.Id, PatientId = patient.Id, Status = AppointmentStatus.Confirmed, CreatedBy = "seed" };
                    // Extra rows for appointments-list filter/pagination tests:
                    // own doctor + patient two, cancelled, two days later.
                    var freeSlot = new Slot { DoctorId = doctor.Id, StartsAt = start.AddHours(2), EndsAt = start.AddHours(2).AddMinutes(30) };
                    var cancelledSlot = new Slot { DoctorId = doctor.Id, StartsAt = start.AddDays(2), EndsAt = start.AddDays(2).AddMinutes(30) };
                    var cancelledAppointment = new Appointment { SlotId = cancelledSlot.Id, PatientId = patientTwo.Id, Status = AppointmentStatus.Cancelled, CreatedBy = "seed" };
                    db.Doctors.AddRange(doctor, otherDoctor);
                    db.Patients.AddRange(patient, patientTwo);
                    db.Slots.AddRange(freeSlot, ownSlot, otherSlot, cancelledSlot);
                    db.Appointments.AddRange(ownAppointment, otherAppointment, cancelledAppointment);
                    db.SaveChanges();
                    PatientId = patient.Id;
                    PatientTwoId = patientTwo.Id;
                    FreeSlotId = freeSlot.Id;
                    OwnAppointmentId = ownAppointment.Id;
                    OtherAppointmentId = otherAppointment.Id;
                    DoctorId = doctor.Id;
                    OtherDoctorId = otherDoctor.Id;
                    SeedDay = DateOnly.FromDateTime(start.UtcDateTime);
                }
            });
        }

        public Guid PatientId { get; private set; }
        public Guid PatientTwoId { get; private set; }
        public Guid FreeSlotId { get; private set; }
        public Guid OwnAppointmentId { get; private set; }
        public Guid OtherAppointmentId { get; private set; }
        public Guid DoctorId { get; private set; }
        public Guid OtherDoctorId { get; private set; }
        public DateOnly SeedDay { get; private set; }
    }

    private readonly Factory _factory;
    public ApiIntegrationTests(Factory factory) => _factory = factory;

    private async Task<HttpClient> SignedInClientAsync()
    {
        var client = _factory.CreateClient();
        var response = await client.PostAsJsonAsync("/api/auth/login",
            new { email = "reception@example.test", password = "CareSlotDemo123!" });
        response.EnsureSuccessStatusCode();
        var body = await response.Content.ReadFromJsonAsync<Dictionary<string, object>>();
        client.DefaultRequestHeaders.Authorization =
            new AuthenticationHeaderValue("Bearer", body!["token"].ToString());
        return client;
    }

    [Fact]
    public async Task Health_is_public()
    {
        var client = _factory.CreateClient();
        var response = await client.GetAsync("/health");
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
    }

    [Fact]
    public async Task Slots_require_authentication()
    {
        var client = _factory.CreateClient();
        var from = Uri.EscapeDataString(DateTimeOffset.UtcNow.ToString("O"));
        var to = Uri.EscapeDataString(DateTimeOffset.UtcNow.AddDays(7).ToString("O"));
        var response = await client.GetAsync(
            $"/api/appointments/slots?from={from}&to={to}");
        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    [Fact]
    public async Task Wrong_password_is_rejected()
    {
        var client = _factory.CreateClient();
        var response = await client.PostAsJsonAsync("/api/auth/login",
            new { email = "reception@example.test", password = "wrong" });
        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    [Fact]
    public async Task Login_hold_confirm_and_audit_flow()
    {
        var client = await SignedInClientAsync();
        // Escape the round-trip timestamps: an unescaped "+00:00" offset is
        // decoded as a space in the query string and fails model binding (400).
        var now = DateTimeOffset.UtcNow;
        var from = Uri.EscapeDataString(now.ToString("O"));
        var to = Uri.EscapeDataString(now.AddDays(7).ToString("O"));
        var slots = await client.GetFromJsonAsync<List<Dictionary<string, object>>>(
            $"/api/appointments/slots?from={from}&to={to}");
        Assert.NotNull(slots);
        Assert.NotEmpty(slots!);
        var slotId = slots[0]["id"].ToString();

        var hold = await client.PostAsJsonAsync("/api/appointments/hold",
            new { slotId, patientId = _factory.PatientId });
        Assert.Equal(HttpStatusCode.Created, hold.StatusCode);
        var held = await hold.Content.ReadFromJsonAsync<Dictionary<string, object>>();
        var appointmentId = held!["id"].ToString();

        var confirm = await client.PostAsJsonAsync($"/api/appointments/{appointmentId}/confirm",
            new { idempotencyKey = "integration-key-1" });
        Assert.Equal(HttpStatusCode.OK, confirm.StatusCode);

        // Retried confirm with the same key returns the same appointment.
        var retry = await client.PostAsJsonAsync($"/api/appointments/{appointmentId}/confirm",
            new { idempotencyKey = "integration-key-1" });
        Assert.Equal(HttpStatusCode.OK, retry.StatusCode);

        var audit = await client.GetFromJsonAsync<List<Dictionary<string, object>>>("/api/insights/audit");
        Assert.NotNull(audit);
        Assert.Contains(audit!, a => a["action"].ToString() == "Confirmed");

        var reminders = await client.GetFromJsonAsync<List<Dictionary<string, object>>>("/api/insights/reminders");
        Assert.NotNull(reminders);
        Assert.Contains(reminders!, r => r["kind"].ToString() == "Confirmation");
        Assert.Contains(reminders!, r => r["kind"].ToString() == "Reminder");

        var reports = await client.GetAsync("/api/insights/reports/doctors");
        Assert.Equal(HttpStatusCode.OK, reports.StatusCode);
    }
}
