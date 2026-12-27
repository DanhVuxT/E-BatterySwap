using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace EBatterySwap.IntegrationTests;

public sealed class Stage4InventoryTests(ApiFixture fixture) : IClassFixture<ApiFixture>
{
    [Fact]
    public async Task Inventory_starts_unavailable_and_customer_cannot_modify_it()
    {
        using var client = fixture.CreateClient(new() { BaseAddress = new Uri("https://localhost") });
        var email = $"{Guid.NewGuid():N}@example.test";
        var registered = await client.PostAsJsonAsync("/api/auth/register", new { email, password = "Password_123456!", fullName = "Admin" });
        var adminId = (await registered.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("data").GetProperty("userId").GetInt64();
        var login = await client.PostAsJsonAsync("/api/auth/login", new { email, password = "Password_123456!" });
        var customerToken = (await login.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("data").GetProperty("accessToken").GetString();
        client.DefaultRequestHeaders.Authorization = new System.Net.Http.Headers.AuthenticationHeaderValue("Bearer", customerToken);
        var stationCode = "S" + Guid.NewGuid().ToString("N")[..10];
        var qr = "Q" + Guid.NewGuid().ToString("N");
        var stationRequest = new { stationCode, stationName = "New Station", address = "Test address", qrIdentifier = qr, latitude = 10.5m, longitude = 106.5m };
        Assert.Equal(HttpStatusCode.Forbidden, (await client.PostAsJsonAsync("/api/stations", stationRequest)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await client.GetAsync("/api/batteries")).StatusCode);

        await fixture.InDatabase(async db =>
        {
            var user = await db.Users.FindAsync(adminId);
            user!.RoleId = await db.Roles.Where(x => x.RoleCode == "ADMIN").Select(x => x.RoleId).SingleAsync();
            await db.SaveChangesAsync();
        });
        login = await client.PostAsJsonAsync("/api/auth/login", new { email, password = "Password_123456!" });
        var adminToken = (await login.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("data").GetProperty("accessToken").GetString();
        client.DefaultRequestHeaders.Authorization = new System.Net.Http.Headers.AuthenticationHeaderValue("Bearer", adminToken);

        var createdStation = await client.PostAsJsonAsync("/api/stations", stationRequest);
        Assert.Equal(HttpStatusCode.Created, createdStation.StatusCode);
        var stationData = (await createdStation.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("data");
        var stationId = stationData.GetProperty("stationId").GetInt64();
        Assert.Equal("Inactive", stationData.GetProperty("operationalStatus").GetString());
        Assert.Equal("Offline", stationData.GetProperty("connectionStatus").GetString());
        Assert.Equal(0, stationData.GetProperty("availableBatteryCount").GetInt32());
        Assert.Equal(HttpStatusCode.Conflict, (await client.PostAsJsonAsync("/api/stations", stationRequest)).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await client.GetAsync($"/api/stations/resolve-qr?qr={qr}")).StatusCode);

        var createdSlot = await client.PostAsJsonAsync($"/api/stations/{stationId}/slots", new { slotNumber = 1 });
        Assert.Equal(HttpStatusCode.Created, createdSlot.StatusCode);
        var slotData = (await createdSlot.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("data");
        var slotId = slotData.GetProperty("slotId").GetInt64();
        Assert.Equal("Unknown", slotData.GetProperty("doorStatus").GetString());
        Assert.Equal("Disabled", slotData.GetProperty("operationalStatus").GetString());
        Assert.Equal(HttpStatusCode.Conflict, (await client.PatchAsJsonAsync($"/api/slots/{slotId}/operational-status",
            new { status = "Available", reason = "Commission" })).StatusCode);

        var serial = "B" + Guid.NewGuid().ToString("N")[..12];
        var createdBattery = await client.PostAsJsonAsync("/api/batteries", new { serialNumber = serial });
        Assert.Equal(HttpStatusCode.Created, createdBattery.StatusCode);
        var batteryData = (await createdBattery.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("data");
        var batteryId = batteryData.GetProperty("batteryId").GetInt64();
        Assert.Equal("Storage", batteryData.GetProperty("locationType").GetString());
        Assert.Equal(HttpStatusCode.Conflict, (await client.PostAsJsonAsync("/api/batteries", new { serialNumber = serial })).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await client.PostAsJsonAsync($"/api/batteries/{batteryId}/move-stored",
            new { destination = "Maintenance", reason = "Inspection" })).StatusCode);
        await fixture.InDatabase(async db => Assert.True(await db.OperationAudits.AnyAsync(x =>
            x.ActorUserId == adminId && x.OperationCode == "CREATE_BATTERY" && x.EntityId == batteryId)));
    }
}
