using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using EBatterySwap.Domain.Entities;
using EBatterySwap.Domain.Enums;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace EBatterySwap.IntegrationTests;

public sealed class Stage4MonitoringTests(ApiFixture fixture) : IClassFixture<ApiFixture>
{
    [Fact]
    public async Task Alert_actions_preserve_actor_and_reject_stale_version()
    {
        using var client = fixture.CreateClient(new() { BaseAddress = new Uri("https://localhost") });
        var email = $"{Guid.NewGuid():N}@example.test";
        var registered = await client.PostAsJsonAsync("/api/auth/register",
            new { email, password = "Password_123456!", fullName = "Operator" });
        var userId = (await registered.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("data").GetProperty("userId").GetInt64();
        await fixture.InDatabase(async db =>
        {
            var user = await db.Users.FindAsync(userId);
            user!.RoleId = await db.Roles.Where(x => x.RoleCode == "STAFF").Select(x => x.RoleId).SingleAsync();
            await db.SaveChangesAsync();
        });
        var login = await client.PostAsJsonAsync("/api/auth/login", new { email, password = "Password_123456!" });
        client.DefaultRequestHeaders.Authorization = new System.Net.Http.Headers.AuthenticationHeaderValue("Bearer",
            (await login.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("data").GetProperty("accessToken").GetString());
        long alertId = 0;
        await fixture.InDatabase(async db =>
        {
            var now = DateTime.UtcNow;
            var station = new Station { StationCode = "M" + Guid.NewGuid().ToString("N")[..8],
                StationName = "Monitoring", Address = "Test", QrIdentifier = Guid.NewGuid().ToString("N"),
                OperationalStatus = StationOperationalStatus.Active, ConnectionStatus = StationConnectionStatus.Offline,
                CreatedAt = now };
            db.Stations.Add(station); await db.SaveChangesAsync();
            var alert = new Alert { StationId = station.StationId, AlertType = "Offline",
                Severity = AlertSeverity.Warning, Title = "Offline", Status = AlertStatus.Open,
                EpisodeKey = $"OFFLINE:{station.StationId}", CreatedAt = now };
            db.Alerts.Add(alert); await db.SaveChangesAsync(); alertId = alert.AlertId;
        });
        var detail = await client.GetFromJsonAsync<JsonElement>($"/api/alerts/{alertId}");
        var firstVersion = detail.GetProperty("data").GetProperty("version").GetString();
        Assert.Equal(HttpStatusCode.Conflict,
            (await client.PostAsJsonAsync($"/api/alerts/{alertId}/resolve",
                new { version = firstVersion, reason = "Too early" })).StatusCode);
        var acknowledged = await client.PostAsJsonAsync($"/api/alerts/{alertId}/acknowledge",
            new { version = firstVersion, reason = "Investigating" });
        Assert.Equal(HttpStatusCode.OK, acknowledged.StatusCode);
        var secondVersion = (await acknowledged.Content.ReadFromJsonAsync<JsonElement>())
            .GetProperty("data").GetProperty("version").GetString();
        Assert.NotEqual(firstVersion, secondVersion);
        Assert.Equal(HttpStatusCode.Conflict,
            (await client.PostAsJsonAsync($"/api/alerts/{alertId}/resolve",
                new { version = firstVersion, reason = "Stale" })).StatusCode);
        Assert.Equal(HttpStatusCode.OK,
            (await client.PostAsJsonAsync($"/api/alerts/{alertId}/resolve",
                new { version = secondVersion, reason = "Fixed" })).StatusCode);
        await fixture.InDatabase(async db =>
        {
            var alert = await db.Alerts.SingleAsync(x => x.AlertId == alertId);
            Assert.Equal(AlertStatus.Resolved, alert.Status);
            Assert.Equal(userId, alert.AcknowledgedByUserId);
            Assert.Equal(userId, alert.ResolvedByUserId);
            Assert.NotNull(alert.AcknowledgedAt); Assert.NotNull(alert.ResolvedAt);
        });
        Assert.Equal(HttpStatusCode.OK, (await client.GetAsync("/api/operations/monitoring/dashboard")).StatusCode);
    }
}
