using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using Xunit;

namespace CareSlot.Tests;

/// <summary>
/// Permission matrix for visit notes (care-record data):
/// anonymous 401; Viewer 403 read+write; Receptionist read-only;
/// Doctor writes/reads only own appointments; Admin any.
/// Also proves versioning: create = v1, edit = v2, both in audit history.
/// </summary>
public sealed class VisitNoteRbacTests : IClassFixture<ApiIntegrationTests.Factory>
{
    private readonly ApiIntegrationTests.Factory _factory;
    public VisitNoteRbacTests(ApiIntegrationTests.Factory factory) => _factory = factory;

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

    private string NoteUrl(Guid appointmentId) =>
        $"/api/appointments/{appointmentId}/visit-note";

    [Fact]
    public async Task Anonymous_and_viewer_cannot_read_or_write_notes()
    {
        var anon = _factory.CreateClient();
        Assert.Equal(HttpStatusCode.Unauthorized,
            (await anon.GetAsync(NoteUrl(_factory.OwnAppointmentId))).StatusCode);

        var viewer = await ClientForAsync("viewer@example.test");
        Assert.Equal(HttpStatusCode.Forbidden,
            (await viewer.GetAsync(NoteUrl(_factory.OwnAppointmentId))).StatusCode);
        var put = await viewer.PutAsJsonAsync(NoteUrl(_factory.OwnAppointmentId),
            new { summary = "Viewer attempt", plan = (string?)null });
        Assert.Equal(HttpStatusCode.Forbidden, put.StatusCode);
    }

    [Fact]
    public async Task Doctor_writes_own_note_versioned_and_receptionist_reads()
    {
        var doctor = await ClientForAsync("doctor@example.test");
        var create = await doctor.PutAsJsonAsync(NoteUrl(_factory.OwnAppointmentId),
            new { summary = "Synthetic check-up, stable.", plan = "Review in 2 weeks." });
        Assert.Equal(HttpStatusCode.OK, create.StatusCode);
        var created = await create.Content.ReadFromJsonAsync<Dictionary<string, object>>();
        Assert.Equal("1", created!["version"].ToString());

        var edit = await doctor.PutAsJsonAsync(NoteUrl(_factory.OwnAppointmentId),
            new { summary = "Synthetic check-up, improving.", plan = "Review in 4 weeks." });
        Assert.Equal(HttpStatusCode.OK, edit.StatusCode);
        var edited = await edit.Content.ReadFromJsonAsync<Dictionary<string, object>>();
        Assert.Equal("2", edited!["version"].ToString());

        var history = await doctor.GetFromJsonAsync<List<Dictionary<string, object>>>(
            NoteUrl(_factory.OwnAppointmentId) + "/history");
        Assert.NotNull(history);
        Assert.Equal(2, history!.Count);
        Assert.Equal("VisitNoteCreated", history[0]["action"].ToString());
        Assert.Equal("VisitNoteUpdated", history[1]["action"].ToString());
        Assert.Contains("stable", history[1]["oldValue"].ToString());

        var reception = await ClientForAsync("reception@example.test");
        Assert.Equal(HttpStatusCode.OK,
            (await reception.GetAsync(NoteUrl(_factory.OwnAppointmentId))).StatusCode);
        var receptionPut = await reception.PutAsJsonAsync(NoteUrl(_factory.OwnAppointmentId),
            new { summary = "Receptionist attempt", plan = (string?)null });
        Assert.Equal(HttpStatusCode.Forbidden, receptionPut.StatusCode);
    }

    [Fact]
    public async Task Doctor_cannot_touch_other_doctors_note_but_admin_can()
    {
        var doctor = await ClientForAsync("doctor@example.test");
        var put = await doctor.PutAsJsonAsync(NoteUrl(_factory.OtherAppointmentId),
            new { summary = "Not my patient", plan = (string?)null });
        Assert.Equal(HttpStatusCode.Forbidden, put.StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden,
            (await doctor.GetAsync(NoteUrl(_factory.OtherAppointmentId))).StatusCode);

        var admin = await ClientForAsync("admin@example.test");
        var adminPut = await admin.PutAsJsonAsync(NoteUrl(_factory.OtherAppointmentId),
            new { summary = "Admin-entered synthetic note.", plan = (string?)null });
        Assert.Equal(HttpStatusCode.OK, adminPut.StatusCode);
    }
}
