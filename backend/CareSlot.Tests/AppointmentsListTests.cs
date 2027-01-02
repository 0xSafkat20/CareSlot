using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using Xunit;

namespace CareSlot.Tests;

/// <summary>
/// GET /api/appointments: RBAC scoping (Doctor own only, Viewer excluded)
/// plus search/date/doctor/status filters and pagination, against the
/// shared seeded factory (own + other doctor confirmed, own cancelled).
/// </summary>
public sealed class AppointmentsListTests : IClassFixture<ApiIntegrationTests.Factory>
{
    private readonly ApiIntegrationTests.Factory _factory;
    public AppointmentsListTests(ApiIntegrationTests.Factory factory) => _factory = factory;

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

    private static async Task<(List<Dictionary<string, object>> Items, int Total, int TotalPages)>
        GetPageAsync(HttpClient client, string query)
    {
        var body = await client.GetFromJsonAsync<Dictionary<string, object>>(
            $"/api/appointments{query}");
        var items = System.Text.Json.JsonSerializer.Deserialize<List<Dictionary<string, object>>>(
            body!["items"].ToString()!)!;
        return (items, int.Parse(body["total"].ToString()!),
            int.Parse(body["totalPages"].ToString()!));
    }

    [Fact]
    public async Task Anonymous_and_viewer_cannot_list_appointments()
    {
        var anon = _factory.CreateClient();
        Assert.Equal(HttpStatusCode.Unauthorized,
            (await anon.GetAsync("/api/appointments")).StatusCode);
        var viewer = await ClientForAsync("viewer@example.test");
        Assert.Equal(HttpStatusCode.Forbidden,
            (await viewer.GetAsync("/api/appointments")).StatusCode);
    }

    [Fact]
    public async Task Doctor_sees_only_own_appointments_even_with_other_doctor_filter()
    {
        var doctor = await ClientForAsync("doctor@example.test");
        var (items, total, _) = await GetPageAsync(doctor, "");
        Assert.Equal(2, total); // own confirmed + own cancelled, not other's
        Assert.All(items, i => Assert.Equal(
            _factory.DoctorId.ToString(), i["doctorId"].ToString()));
        var (filtered, filteredTotal, _) = await GetPageAsync(
            doctor, $"?doctorId={_factory.OtherDoctorId}");
        Assert.Equal(0, filteredTotal);
        Assert.Empty(filtered);
    }

    [Fact]
    public async Task Receptionist_searches_by_name_and_phone_and_filters()
    {
        var reception = await ClientForAsync("reception@example.test");
        var (_, all, _) = await GetPageAsync(reception, "");
        Assert.Equal(3, all);
        var (byName, nameTotal, _) = await GetPageAsync(reception, "?search=patient%20two");
        Assert.Equal(1, nameTotal);
        Assert.Equal("Cancelled", byName[0]["status"].ToString());
        var (_, phoneTotal, _) = await GetPageAsync(reception, "?search=0000002");
        Assert.Equal(1, phoneTotal);
        var (_, statusTotal, _) = await GetPageAsync(reception, "?status=confirmed");
        Assert.Equal(2, statusTotal);
        var (_, dateTotal, _) = await GetPageAsync(
            reception, $"?date={_factory.SeedDay:yyyy-MM-dd}");
        Assert.Equal(2, dateTotal); // cancelled is two days later
        var (_, doctorTotal, _) = await GetPageAsync(
            reception, $"?doctorId={_factory.OtherDoctorId}");
        Assert.Equal(1, doctorTotal);
        var bad = await reception.GetAsync("/api/appointments?status=nope");
        Assert.Equal(HttpStatusCode.BadRequest, bad.StatusCode);
    }

    [Fact]
    public async Task Pagination_clamps_and_pages()
    {
        var admin = await ClientForAsync("admin@example.test");
        var (first, total, pages) = await GetPageAsync(admin, "?page=1&pageSize=2");
        Assert.Equal(3, total);
        Assert.Equal(2, pages);
        Assert.Equal(2, first.Count);
        var (second, _, _) = await GetPageAsync(admin, "?page=2&pageSize=2");
        Assert.Single(second);
        var (clamped, _, _) = await GetPageAsync(admin, "?page=0&pageSize=500");
        Assert.Equal(3, clamped.Count); // pageSize clamped to 100, page to 1
    }

    [Fact]
    public async Task Doctors_dropdown_is_role_scoped()
    {
        var doctor = await ClientForAsync("doctor@example.test");
        var own = await doctor.GetFromJsonAsync<List<Dictionary<string, object>>>(
            "/api/appointments/doctors");
        Assert.Single(own!);
        Assert.Equal(_factory.DoctorId.ToString(), own![0]["id"].ToString());
        var reception = await ClientForAsync("reception@example.test");
        var all = await reception.GetFromJsonAsync<List<Dictionary<string, object>>>(
            "/api/appointments/doctors");
        Assert.Equal(2, all!.Count);
    }
}
