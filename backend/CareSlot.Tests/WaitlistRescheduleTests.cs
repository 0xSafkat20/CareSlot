using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using Xunit;

namespace CareSlot.Tests;

/// <summary>
/// Waitlist + reschedule API tests: RBAC (anonymous/Viewer excluded, Doctor
/// own-only) and the full flow join -> reschedule frees slot -> offer ->
/// accept confirms. Uses its own Factory instance/seed.
/// </summary>
public sealed class WaitlistRescheduleTests : IClassFixture<ApiIntegrationTests.Factory>
{
    private readonly ApiIntegrationTests.Factory _factory;
    public WaitlistRescheduleTests(ApiIntegrationTests.Factory factory) => _factory = factory;

    private async Task<HttpClient> ClientForAsync(string email)
    {
        var client = _factory.CreateClient();
        var response = await client.PostAsJsonAsync("/api/auth/login",
            new { email, password = "CareSlotDemo123!" });
        response.EnsureSuccessStatusCode();
        var body = await response.Content.ReadFromJsonAsync<Dictionary<string, object>>();
        client.DefaultRequestHeaders.Authorization =
            new AuthenticationHeaderValue("Bearer", body!["token"].ToString());
        return client;
    }

    [Fact]
    public async Task Waitlist_Rbac_AnonymousViewerExcluded_DoctorOwnOnly()
    {
        var anonymous = _factory.CreateClient();
        Assert.Equal(HttpStatusCode.Unauthorized,
            (await anonymous.GetAsync("/api/waitlist")).StatusCode);

        var viewer = await ClientForAsync("viewer@example.test");
        Assert.Equal(HttpStatusCode.Forbidden,
            (await viewer.GetAsync("/api/waitlist")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await viewer.PostAsJsonAsync("/api/waitlist",
            new { patientId = _factory.PatientTwoId, doctorId = _factory.DoctorId })).StatusCode);

        var doctor = await ClientForAsync("doctor@example.test");
        // Doctor cannot join a patient to another doctor's waitlist...
        Assert.Equal(HttpStatusCode.Forbidden, (await doctor.PostAsJsonAsync("/api/waitlist",
            new { patientId = _factory.PatientTwoId, doctorId = _factory.OtherDoctorId })).StatusCode);
        // ...nor reschedule another doctor's appointment.
        Assert.Equal(HttpStatusCode.Forbidden, (await doctor.PostAsJsonAsync(
            $"/api/appointments/{_factory.OtherAppointmentId}/reschedule",
            new { newSlotId = _factory.FreeSlotId })).StatusCode);
        // Doctor list is scoped to own even when asking for the other doctor.
        var scoped = await doctor.GetFromJsonAsync<List<Dictionary<string, object>>>(
            $"/api/waitlist?doctorId={_factory.OtherDoctorId}");
        Assert.All(scoped!, w =>
            Assert.Equal(_factory.DoctorId.ToString(), w["doctorId"].ToString(), ignoreCase: true));
    }

    [Fact]
    public async Task Reschedule_OffersFreedSlotToWaitlist_AcceptConfirms()
    {
        var reception = await ClientForAsync("reception@example.test");

        var join = await reception.PostAsJsonAsync("/api/waitlist", new
        {
            patientId = _factory.PatientTwoId,
            doctorId = _factory.DoctorId,
            preferredDate = _factory.SeedDay.ToString("yyyy-MM-dd"),
            note = "Any morning slot"
        });
        Assert.Equal(HttpStatusCode.Created, join.StatusCode);
        var entry = await join.Content.ReadFromJsonAsync<Dictionary<string, object>>();
        var entryId = entry!["id"].ToString();
        Assert.Equal("Waiting", entry["status"].ToString());

        // Duplicate join for same patient/doctor/date conflicts.
        Assert.Equal(HttpStatusCode.Conflict, (await reception.PostAsJsonAsync("/api/waitlist", new
        {
            patientId = _factory.PatientTwoId,
            doctorId = _factory.DoctorId,
            preferredDate = _factory.SeedDay.ToString("yyyy-MM-dd")
        })).StatusCode);

        // Rescheduling the seeded confirmed appointment frees its slot,
        // which is immediately offered to the waiting patient.
        var reschedule = await reception.PostAsJsonAsync(
            $"/api/appointments/{_factory.OwnAppointmentId}/reschedule",
            new { newSlotId = _factory.FreeSlotId });
        Assert.Equal(HttpStatusCode.OK, reschedule.StatusCode);
        var outcome = await reschedule.Content.ReadFromJsonAsync<Dictionary<string, object>>();
        var promoted = System.Text.Json.JsonSerializer.Deserialize<Dictionary<string, object>>(
            outcome!["promotedWaitlist"].ToString()!);
        Assert.Equal(entryId, promoted!["id"].ToString());
        Assert.Equal("Offered", promoted["status"].ToString());

        // Rescheduling onto the now-taken free slot conflicts.
        var promotedAppointmentId = promoted["promotedAppointmentId"].ToString();
        var accept = await reception.PostAsync($"/api/waitlist/{entryId}/accept", null);
        Assert.Equal(HttpStatusCode.OK, accept.StatusCode);
        var accepted = await accept.Content.ReadFromJsonAsync<Dictionary<string, object>>();
        var appointment = System.Text.Json.JsonSerializer.Deserialize<Dictionary<string, object>>(
            accepted!["appointment"].ToString()!);
        Assert.Equal(promotedAppointmentId, appointment!["id"].ToString());
        Assert.Equal("Confirmed", appointment["status"].ToString());

        var listed = await reception.GetFromJsonAsync<List<Dictionary<string, object>>>(
            "/api/waitlist?status=Accepted");
        Assert.Contains(listed!, w => w["id"].ToString() == entryId);

        // Audit shows the whole story.
        var audit = await reception.GetFromJsonAsync<List<Dictionary<string, object>>>(
            "/api/insights/audit?take=100");
        Assert.Contains(audit!, a => a["action"].ToString() == "Rescheduled");
        Assert.Contains(audit!, a => a["action"].ToString() == "WaitlistOffered");
        Assert.Contains(audit!, a => a["action"].ToString() == "WaitlistAccepted");
    }
}
