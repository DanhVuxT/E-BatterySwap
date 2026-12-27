using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace EBatterySwap.IntegrationTests;

public sealed class Stage4TelemetryTests(ApiFixture fixture) : IClassFixture<ApiFixture>
{
    [Fact]
    public async Task Manual_measurement_replay_and_old_measurement_keep_latest_snapshot()
    {
        using var client = fixture.CreateClient(new() { BaseAddress = new Uri("https://localhost") });
        var email = $"{Guid.NewGuid():N}@example.test";
        var registered = await client.PostAsJsonAsync("/api/auth/register",
            new { email, password = "Password_123456!", fullName = "Admin" });
        var adminId = (await registered.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("data").GetProperty("userId").GetInt64();
        await fixture.InDatabase(async db =>
        {
            var user = await db.Users.FindAsync(adminId);
            user!.RoleId = await db.Roles.Where(x => x.RoleCode == "ADMIN").Select(x => x.RoleId).SingleAsync();
            await db.SaveChangesAsync();
        });
        var login = await client.PostAsJsonAsync("/api/auth/login", new { email, password = "Password_123456!" });
        client.DefaultRequestHeaders.Authorization = new System.Net.Http.Headers.AuthenticationHeaderValue("Bearer",
            (await login.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("data").GetProperty("accessToken").GetString());
        var batteryResponse = await client.PostAsJsonAsync("/api/batteries",
            new { serialNumber = "T" + Guid.NewGuid().ToString("N")[..12] });
        var batteryId = (await batteryResponse.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("data").GetProperty("batteryId").GetInt64();
        async Task<HttpResponseMessage> Record(string key, decimal soc, DateTime measuredAt)
        {
            using var message = new HttpRequestMessage(HttpMethod.Post, $"/api/operations/batteries/{batteryId}/telemetry")
            { Content = JsonContent.Create(new { soc, soh = 91m, temperature = 28m, measuredAt }) };
            message.Headers.Add("Idempotency-Key", key);
            return await client.SendAsync(message);
        }
        var recentAt = DateTime.UtcNow.AddSeconds(-10);
        var key = Guid.NewGuid().ToString("N");
        Assert.Equal(HttpStatusCode.Created, (await Record(key, 83.7m, recentAt)).StatusCode);
        Assert.Equal(HttpStatusCode.Created, (await Record(key, 83.7m, recentAt)).StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, (await Record(key, 70m, recentAt)).StatusCode);
        Assert.Equal(HttpStatusCode.Created,
            (await Record(Guid.NewGuid().ToString("N"), 65m, recentAt.AddMinutes(-1))).StatusCode);
        await fixture.InDatabase(async db =>
        {
            var battery = await db.Batteries.SingleAsync(x => x.BatteryId == batteryId);
            Assert.Equal(83.7m, battery.Soc);
            Assert.Equal(2, await db.BatteryTelemetries.CountAsync(x => x.BatteryId == batteryId));
        });
        var latest = await client.GetFromJsonAsync<JsonElement>($"/api/batteries/{batteryId}/telemetry/latest");
        Assert.Equal(83.7m, latest.GetProperty("data").GetProperty("soc").GetDecimal());
    }
}
