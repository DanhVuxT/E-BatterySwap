using System.Net;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using EBatterySwap.Domain.Entities;
using EBatterySwap.Domain.Enums;
using EBatterySwap.Infrastructure.BackgroundJobs;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace EBatterySwap.IntegrationTests;

public sealed class ChargingReconciliationTests(ApiFixture fixture) : IClassFixture<ApiFixture>
{
    [Theory]
    [InlineData(false, false)]
    [InlineData(true, false)]
    [InlineData(false, true)]
    [InlineData(true, true)]
    public async Task Reconciliation_requires_fresh_fenced_evidence_and_preserves_resources_until_stopped(bool running, bool stopRequest)
    {
        using var actor = fixture.CreateClient(new() { BaseAddress = new Uri("https://localhost") });
        var email = $"reconcile-{Guid.NewGuid():N}@test.local";
        var registered = await actor.PostAsJsonAsync("/api/auth/register", new { email, password = "12345678", fullName = "Operator" });
        var userId = (await registered.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("data").GetProperty("userId").GetInt64();
        await fixture.InDatabase(async db => { (await db.Users.FindAsync(userId))!.RoleId = await db.Roles.Where(x => x.RoleCode == "STAFF").Select(x => x.RoleId).SingleAsync(); await db.SaveChangesAsync(); });
        var login = await actor.PostAsJsonAsync("/api/auth/login", new { email, password = "12345678" });
        actor.DefaultRequestHeaders.Authorization = new("Bearer", (await login.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("data").GetProperty("accessToken").GetString());
        long stationId = 0, slotId = 0, batteryId = 0, sourceId = 0;
        var key = Guid.NewGuid().ToString("N"); var secret = Guid.NewGuid().ToString("N");
        await fixture.InDatabase(async db =>
        {
            var now = DateTime.UtcNow;
            var station = new Station { StationCode = key[..20], StationName = "Reconcile", Address = "Test", QrIdentifier = key,
                OperationalStatus = StationOperationalStatus.Active, ConnectionStatus = StationConnectionStatus.Online, LastSeenAt = now, CreatedAt = now };
            db.Stations.Add(station); await db.SaveChangesAsync(); stationId = station.StationId;
            var slot = new Slot { StationId = stationId, SlotNumber = 1, DoorStatus = SlotDoorStatus.Closed,
                LockStatus = SlotLockStatus.Locked, OperationalStatus = SlotOperationalStatus.Available, CreatedAt = now };
            db.Slots.Add(slot); await db.SaveChangesAsync(); slotId = slot.SlotId;
            var battery = new Battery { SerialNumber = key, CurrentSlotId = slotId, LocationType = BatteryLocationType.Slot,
                Soc = 40, Soh = 95, Temperature = 25, LastTelemetryAt = now, OperationalStatus = BatteryOperationalStatus.Normal, CreatedAt = now };
            db.Batteries.Add(battery); await db.SaveChangesAsync(); batteryId = battery.BatteryId;
            ChargingSession? session = null;
            if (stopRequest) { session = new ChargingSession { BatteryId = batteryId, SlotId = slotId, StartedAt = now.AddSeconds(-5), Status = ChargingSessionStatus.Charging }; db.ChargingSessions.Add(session); await db.SaveChangesAsync(); }
            var source = new StationCommand { StationId = stationId, SlotId = slotId, ChargingSessionId = session?.ChargingSessionId,
                CommandType = stopRequest ? "STOP_CHARGING" : "START_CHARGING", Status = StationCommandStatus.Timeout, CreatedAt = now.AddSeconds(-2),
                Payload = JsonSerializer.Serialize(new { version = 1, batteryId, reason = "Over temperature", outcome = "Failed" }) };
            db.StationCommands.Add(source); await db.SaveChangesAsync(); sourceId = source.CommandId;
            db.ResourceReservations.AddRange(
                new ResourceReservation { ResourceType = "BATTERY", ResourceId = batteryId, BatteryId = batteryId, OwnerType = "CHARGING", OwnerId = session?.ChargingSessionId ?? sourceId, CreatedAt = now },
                new ResourceReservation { ResourceType = "SLOT", ResourceId = slotId, SlotId = slotId, OwnerType = "CHARGING", OwnerId = session?.ChargingSessionId ?? sourceId, CreatedAt = now });
            db.StationCredentials.Add(new StationCredential { StationId = stationId, KeyIdentifier = key, SecretHash = SHA256.HashData(Encoding.UTF8.GetBytes(secret)), CreatedAt = now });
            await db.SaveChangesAsync();
        });
        using var customer = fixture.CreateClient(new() { BaseAddress = new Uri("https://localhost") });
        Assert.Equal(HttpStatusCode.Unauthorized, (await customer.PostAsync($"/api/charging-requests/{sourceId}/reconcile", null)).StatusCode);
        var request = await actor.PostAsync($"/api/charging-requests/{sourceId}/reconcile", null);
        Assert.Equal(HttpStatusCode.Accepted, request.StatusCode);
        var snapshotId = (await request.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("data").GetProperty("commandId").GetInt64();
        var repeated = await actor.PostAsync($"/api/charging-requests/{sourceId}/reconcile", null);
        Assert.Equal(snapshotId, (await repeated.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("data").GetProperty("commandId").GetInt64());
        using var device = fixture.CreateClient(new() { BaseAddress = new Uri("https://localhost") });
        device.DefaultRequestHeaders.Add("X-Station-Key-Id", key); device.DefaultRequestHeaders.Add("X-Station-Secret", secret);
        await device.GetAsync($"/api/simulator/stations/{stationId}/commands");
        async Task AwaitEvent(string identifier, EventProcessingStatus expected = EventProcessingStatus.Processed)
        {
            for (var i = 0; i < 30; i++)
            {
                using var scope = fixture.Services.CreateScope();
                await scope.ServiceProvider.GetRequiredService<StationEventProcessor>().ProcessOneAsync(default);
                EventProcessingStatus state = EventProcessingStatus.Pending;
                await fixture.InDatabase(async db => state = await db.StationEvents.Where(x => x.EventIdentifier == identifier && x.StationId == stationId).Select(x => x.ProcessingStatus).SingleAsync());
                if (state != EventProcessingStatus.Pending) { Assert.Equal(expected, state); return; }
                await Task.Delay(100);
            }
            Assert.Fail("Worker did not process reconciliation evidence.");
        }
        async Task SendSnapshot(long? fence)
        {
            var identifier = Guid.NewGuid().ToString("N");
            var response = await device.PostAsJsonAsync($"/api/simulator/stations/{stationId}/snapshots", new { version = 1,
                eventIdentifier = identifier, occurredAt = DateTime.UtcNow, commandId = snapshotId,
                slots = new[] { new { slotId, doorStatus = "CLOSED", lockStatus = "LOCKED", batteryId, charging = running, chargingFence = fence } } });
            Assert.Equal(HttpStatusCode.Accepted, response.StatusCode); await AwaitEvent(identifier);
        }
        await SendSnapshot(null);
        await fixture.InDatabase(async db => Assert.Equal(2, await db.ResourceReservations.CountAsync(x => x.ReleasedAt == null && (x.BatteryId == batteryId || x.SlotId == slotId))));
        await SendSnapshot(snapshotId);
        long stopId = 0;
        await fixture.InDatabase(async db =>
        {
            Assert.Equal(running ? 2 : 0, await db.ResourceReservations.CountAsync(x => x.ReleasedAt == null && (x.BatteryId == batteryId || x.SlotId == slotId)));
            Assert.Equal(StationCommandStatus.Succeeded, (await db.StationCommands.FindAsync(snapshotId))!.Status);
            if (running) { var session = await db.ChargingSessions.SingleAsync(x => x.BatteryId == batteryId); Assert.Equal(ChargingSessionStatus.Charging, session.Status); stopId = await db.StationCommands.Where(x => x.ChargingSessionId == session.ChargingSessionId && x.CommandType == "STOP_CHARGING" && x.Status == StationCommandStatus.Pending).Select(x => x.CommandId).SingleAsync(); }
            else if (stopRequest) Assert.Equal(ChargingSessionStatus.Failed, (await db.ChargingSessions.SingleAsync(x => x.BatteryId == batteryId)).Status);
            else Assert.False(await db.ChargingSessions.AnyAsync(x => x.BatteryId == batteryId));
        });
        // Repeated correlated evidence cannot manufacture a second session or release resources early.
        await SendSnapshot(snapshotId);
        if (running)
        {
            await device.GetAsync($"/api/simulator/stations/{stationId}/commands");
            var identifier = Guid.NewGuid().ToString("N");
            await device.PostAsJsonAsync($"/api/simulator/stations/{stationId}/events", new { version = 1, eventIdentifier = identifier,
                eventType = "CHARGING_STOPPED", occurredAt = DateTime.UtcNow, commandId = stopId, slotId, batteryId });
            await AwaitEvent(identifier);
            await fixture.InDatabase(async db =>
            {
                Assert.Equal(stopRequest ? ChargingSessionStatus.Failed : ChargingSessionStatus.Interrupted, (await db.ChargingSessions.SingleAsync(x => x.BatteryId == batteryId)).Status);
                Assert.Equal(0, await db.ResourceReservations.CountAsync(x => x.ReleasedAt == null && (x.BatteryId == batteryId || x.SlotId == slotId)));
            });
        }
    }
}
