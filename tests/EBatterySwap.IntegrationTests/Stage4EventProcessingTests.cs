using System.Net;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text;
using EBatterySwap.Domain.Entities;
using EBatterySwap.Domain.Enums;
using EBatterySwap.Infrastructure.BackgroundJobs;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace EBatterySwap.IntegrationTests;

public sealed class Stage4EventProcessingTests(ApiFixture fixture) : IClassFixture<ApiFixture>
{
    [Fact]
    public async Task Simulator_telemetry_event_updates_history_once_and_only_newer_snapshot()
    {
        long stationId = 0, slotId = 0, batteryId = 0;
        var keyId = Guid.NewGuid().ToString("N");
        var secret = Convert.ToBase64String(RandomNumberGenerator.GetBytes(32));
        await fixture.InDatabase(async db =>
        {
            var station = new Station { StationCode = "E" + Guid.NewGuid().ToString("N")[..8],
                StationName = "Event station", Address = "Test", QrIdentifier = Guid.NewGuid().ToString("N"),
                OperationalStatus = StationOperationalStatus.Active, ConnectionStatus = StationConnectionStatus.Online,
                CreatedAt = DateTime.UtcNow };
            db.Stations.Add(station); await db.SaveChangesAsync(); stationId = station.StationId;
            var slot = new Slot { StationId = stationId, SlotNumber = 1,
                DoorStatus = SlotDoorStatus.Closed, LockStatus = SlotLockStatus.Locked,
                OperationalStatus = SlotOperationalStatus.Available, CreatedAt = DateTime.UtcNow };
            db.Slots.Add(slot); await db.SaveChangesAsync(); slotId = slot.SlotId;
            var battery = new Battery { SerialNumber = "E" + Guid.NewGuid().ToString("N")[..12],
                OperationalStatus = BatteryOperationalStatus.Normal, LocationType = BatteryLocationType.Slot,
                CurrentSlotId = slotId, CreatedAt = DateTime.UtcNow };
            db.Batteries.Add(battery); await db.SaveChangesAsync(); batteryId = battery.BatteryId;
            db.StationCredentials.Add(new StationCredential { StationId = stationId, KeyIdentifier = keyId,
                SecretHash = SHA256.HashData(Encoding.UTF8.GetBytes(secret)), CreatedAt = DateTime.UtcNow });
            await db.SaveChangesAsync();
        });
        using var client = fixture.CreateClient(new() { BaseAddress = new Uri("https://localhost") });
        client.DefaultRequestHeaders.Add("X-Station-Key-Id", keyId);
        client.DefaultRequestHeaders.Add("X-Station-Secret", secret);
        var recentAt = DateTime.UtcNow.AddSeconds(-10);
        var eventId = Guid.NewGuid().ToString("N");
        var recent = new { version = 1, eventIdentifier = eventId, eventType = "TELEMETRY_MEASURED",
            occurredAt = recentAt, slotId, batteryId,
            payload = new { version = 1, soc = 90m, soh = 91m, temperature = 30m } };
        Assert.Equal(HttpStatusCode.Accepted,
            (await client.PostAsJsonAsync($"/api/simulator/stations/{stationId}/events", recent)).StatusCode);
        async Task WaitProcessed(string identifier)
        {
            for (var attempt = 0; attempt < 30; attempt++)
            {
                using (var scope = fixture.Services.CreateScope())
                    await scope.ServiceProvider.GetRequiredService<StationEventProcessor>().ProcessOneAsync(CancellationToken.None);
                var status = EventProcessingStatus.Pending;
                await fixture.InDatabase(async db => status = await db.StationEvents
                    .Where(x => x.StationId == stationId && x.EventIdentifier == identifier)
                    .Select(x => x.ProcessingStatus).SingleAsync());
                if (status == EventProcessingStatus.Processed) return;
                if (status == EventProcessingStatus.Failed) Assert.Fail("Station event processing failed.");
                await Task.Delay(100);
            }
            Assert.Fail("Station event remained pending.");
        }
        await WaitProcessed(eventId);
        var replay = await client.PostAsJsonAsync($"/api/simulator/stations/{stationId}/events", recent);
        Assert.Equal(HttpStatusCode.Accepted, replay.StatusCode);
        Assert.Equal(200, (await replay.Content.ReadFromJsonAsync<System.Text.Json.JsonElement>())
            .GetProperty("data")[0].GetProperty("status").GetInt32());
        var oldId = Guid.NewGuid().ToString("N");
        var old = new { version = 1, eventIdentifier = oldId, eventType = "TELEMETRY_MEASURED",
            occurredAt = recentAt.AddMinutes(-1), slotId, batteryId,
            payload = new { version = 1, soc = 20m, soh = 80m, temperature = 25m } };
        Assert.Equal(HttpStatusCode.Accepted,
            (await client.PostAsJsonAsync($"/api/simulator/stations/{stationId}/events", old)).StatusCode);
        await WaitProcessed(oldId);
        await fixture.InDatabase(async db =>
        {
            var battery = await db.Batteries.SingleAsync(x => x.BatteryId == batteryId);
            Assert.Equal(90m, battery.Soc);
            Assert.Equal(2, await db.BatteryTelemetries.CountAsync(x => x.BatteryId == batteryId));
            Assert.Equal(2, await db.StationEvents.CountAsync(x => x.StationId == stationId && x.ProcessingStatus == EventProcessingStatus.Processed));
        });
    }
}
