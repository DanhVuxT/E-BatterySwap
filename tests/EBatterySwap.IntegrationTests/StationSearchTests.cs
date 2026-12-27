using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using EBatterySwap.Domain.Entities;
using EBatterySwap.Domain.Enums;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace EBatterySwap.IntegrationTests;

public sealed class StationSearchTests(ApiFixture fixture) : IClassFixture<ApiFixture>
{
    [Fact]
    public async Task Distance_radius_connection_and_ready_filter_apply_before_pagination()
    {
        using var client = fixture.CreateClient(new() { BaseAddress = new Uri("https://localhost") });
        var tag = "GEO-" + Guid.NewGuid().ToString("N")[..12];
        await client.PostAsJsonAsync("/api/auth/register", new { email = tag + "@test.local", password = "12345678", fullName = "Geo" });
        var login = await client.PostAsJsonAsync("/api/auth/login", new { email = tag + "@test.local", password = "12345678" });
        client.DefaultRequestHeaders.Authorization = new("Bearer", (await login.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("data").GetProperty("accessToken").GetString());
        var ids = new List<long>();
        await fixture.InDatabase(async db =>
        {
            // The closest station is deliberately created last, after a far and missing-coordinate station.
            foreach (var (lat, lon, connected) in new (decimal?, decimal?, StationConnectionStatus)[] {
                (0, 2, StationConnectionStatus.Offline), (null, null, StationConnectionStatus.Online),
                (0, 0.05m, StationConnectionStatus.Online), (0, 0, StationConnectionStatus.Online) })
            {
                var station = new Station { StationCode = tag + ids.Count, StationName = tag, Address = "Geo", QrIdentifier = Guid.NewGuid().ToString(),
                    Latitude = lat, Longitude = lon, OperationalStatus = StationOperationalStatus.Active,
                    ConnectionStatus = connected, LastSeenAt = DateTime.UtcNow, CreatedAt = DateTime.UtcNow };
                db.Stations.Add(station); await db.SaveChangesAsync(); ids.Add(station.StationId);
            }
            var slot = new Slot { StationId = ids[2], SlotNumber = 1, OperationalStatus = SlotOperationalStatus.Available,
                DoorStatus = SlotDoorStatus.Closed, LockStatus = SlotLockStatus.Locked, CreatedAt = DateTime.UtcNow };
            db.Slots.Add(slot); await db.SaveChangesAsync();
            db.Batteries.Add(new Battery { SerialNumber = tag, CurrentSlotId = slot.SlotId, LocationType = BatteryLocationType.Slot,
                OperationalStatus = BatteryOperationalStatus.Normal, Soc = 100, Soh = 95, Temperature = 25,
                LastTelemetryAt = DateTime.UtcNow, CreatedAt = DateTime.UtcNow }); await db.SaveChangesAsync();
        });
        async Task<JsonElement> Read(string query)
        {
            var response = await client.GetAsync($"/api/stations?search={tag}&{query}");
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            return (await response.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("data");
        }
        var first = await Read("latitude=0&longitude=0&pageSize=1");
        Assert.Equal(4, first.GetProperty("totalCount").GetInt32());
        Assert.Equal(ids[3], first.GetProperty("items")[0].GetProperty("stationId").GetInt64());
        Assert.InRange(first.GetProperty("items")[0].GetProperty("distanceKm").GetDouble(), 0, 0.001);
        var second = await Read("latitude=0&longitude=0&pageSize=1&page=2");
        Assert.Equal(ids[2], second.GetProperty("items")[0].GetProperty("stationId").GetInt64());
        var radius = await Read("latitude=0&longitude=0&radiusKm=10&pageSize=1");
        Assert.Equal(2, radius.GetProperty("totalCount").GetInt32());
        var ready = await Read("connectionStatus=Online&hasReadyBatteries=true&latitude=0&longitude=0&pageSize=1");
        Assert.Equal(1, ready.GetProperty("totalCount").GetInt32());
        Assert.Equal(ids[2], ready.GetProperty("items")[0].GetProperty("stationId").GetInt64());
        Assert.Equal(1, ready.GetProperty("items")[0].GetProperty("availableBatteryCount").GetInt32());
        var missing = await Read("latitude=0&longitude=0&page=4&pageSize=1");
        Assert.Equal(JsonValueKind.Null, missing.GetProperty("items")[0].GetProperty("distanceKm").ValueKind);
        var offline = await Read("connectionStatus=Offline&hasReadyBatteries=false");
        Assert.Equal(1, offline.GetProperty("totalCount").GetInt32());
        foreach (var bad in new[] { "latitude=91&longitude=0", "latitude=0", "radiusKm=1", "connectionStatus=1", "latitude=0&longitude=0&radiusKm=-1" })
            Assert.Equal(HttpStatusCode.BadRequest, (await client.GetAsync("/api/stations?" + bad)).StatusCode);
    }
}
