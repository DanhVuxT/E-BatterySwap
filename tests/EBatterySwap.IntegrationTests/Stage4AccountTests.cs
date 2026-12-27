using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace EBatterySwap.IntegrationTests;

public sealed class Stage4AccountTests(ApiFixture fixture) : IClassFixture<ApiFixture>
{
    [Fact]
    public async Task Staff_can_query_vehicles_but_customer_cannot()
    {
        using var client = fixture.CreateClient(new() { BaseAddress = new Uri("https://localhost") });
        var email = $"{Guid.NewGuid():N}@example.test";
        var registered = await client.PostAsJsonAsync("/api/auth/register", new { email, password = "Password_123456!", fullName = "Operator" });
        var id = (await registered.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("data").GetProperty("userId").GetInt64();
        var login = await client.PostAsJsonAsync("/api/auth/login", new { email, password = "Password_123456!" });
        var customerToken = (await login.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("data").GetProperty("accessToken").GetString();
        client.DefaultRequestHeaders.Authorization = new System.Net.Http.Headers.AuthenticationHeaderValue("Bearer", customerToken);
        Assert.Equal(HttpStatusCode.Forbidden, (await client.GetAsync("/api/operations/vehicles")).StatusCode);
        await fixture.InDatabase(async db =>
        {
            var user = await db.Users.FindAsync(id);
            user!.RoleId = await db.Roles.Where(x => x.RoleCode == "STAFF").Select(x => x.RoleId).SingleAsync();
            await db.SaveChangesAsync();
        });
        login = await client.PostAsJsonAsync("/api/auth/login", new { email, password = "Password_123456!" });
        var staffToken = (await login.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("data").GetProperty("accessToken").GetString();
        client.DefaultRequestHeaders.Authorization = new System.Net.Http.Headers.AuthenticationHeaderValue("Bearer", staffToken);
        Assert.Equal(HttpStatusCode.OK, (await client.GetAsync("/api/operations/vehicles")).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await client.PatchAsJsonAsync("/api/operations/vehicles/1/status", new { status = "Broken" })).StatusCode);
    }

    [Fact]
    public async Task Admin_creates_staff_without_exposing_password_and_can_filter_accounts()
    {
        using var client = fixture.CreateClient(new() { BaseAddress = new Uri("https://localhost") });
        var email = $"{Guid.NewGuid():N}@example.test";
        var registered = await client.PostAsJsonAsync("/api/auth/register", new { email, password = "Password_123456!", fullName = "Administrator" });
        var adminId = (await registered.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("data").GetProperty("userId").GetInt64();
        await fixture.InDatabase(async db =>
        {
            var user = await db.Users.FindAsync(adminId);
            user!.RoleId = await db.Roles.Where(x => x.RoleCode == "ADMIN").Select(x => x.RoleId).SingleAsync();
            await db.SaveChangesAsync();
        });
        var login = await client.PostAsJsonAsync("/api/auth/login", new { email, password = "Password_123456!" });
        var token = (await login.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("data").GetProperty("accessToken").GetString();
        client.DefaultRequestHeaders.Authorization = new System.Net.Http.Headers.AuthenticationHeaderValue("Bearer", token);

        var staffEmail = $"{Guid.NewGuid():N}@example.test";
        var created = await client.PostAsJsonAsync("/api/users/staff", new { email = staffEmail, password = "Password_123456!", fullName = "Operator" });
        Assert.Equal(HttpStatusCode.Created, created.StatusCode);
        var body = await created.Content.ReadAsStringAsync();
        Assert.DoesNotContain("password", body, StringComparison.OrdinalIgnoreCase);
        var staffId = JsonDocument.Parse(body).RootElement.GetProperty("data").GetProperty("userId").GetInt64();
        await fixture.InDatabase(async db => Assert.True(await db.OperationAudits.AnyAsync(x =>
            x.ActorUserId == adminId && x.OperationCode == "CREATE_STAFF" && x.EntityId == staffId)));
        Assert.Equal(HttpStatusCode.OK, (await client.GetAsync($"/api/users/{staffId}")).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await client.GetAsync("/api/users?role=STAFF&status=ACTIVE")).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await client.GetAsync("/api/users?role=OWNER")).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await client.GetAsync("/api/roles")).StatusCode);
    }
}
