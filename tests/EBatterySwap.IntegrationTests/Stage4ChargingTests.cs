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

public sealed class Stage4ChargingTests(ApiFixture fixture) : IClassFixture<ApiFixture>
{
    [Fact]
    public async Task Charging_session_follows_physical_start_and_stop_events()
    {
        using var operatorClient = fixture.CreateClient(new() { BaseAddress = new Uri("https://localhost") });
        var email = $"{Guid.NewGuid():N}@example.test";
        var registered = await operatorClient.PostAsJsonAsync("/api/auth/register",
            new { email, password = "Password_123456!", fullName = "Operator" });
        var userId = (await registered.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("data").GetProperty("userId").GetInt64();
        await fixture.InDatabase(async db =>
        {
            var user = await db.Users.FindAsync(userId);
            user!.RoleId = await db.Roles.Where(x => x.RoleCode == "STAFF").Select(x => x.RoleId).SingleAsync();
            await db.SaveChangesAsync();
        });
        var login = await operatorClient.PostAsJsonAsync("/api/auth/login", new { email, password = "Password_123456!" });
        operatorClient.DefaultRequestHeaders.Authorization = new System.Net.Http.Headers.AuthenticationHeaderValue("Bearer",
            (await login.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("data").GetProperty("accessToken").GetString());
        long stationId = 0, slotId = 0, batteryId = 0;
        var keyId = Guid.NewGuid().ToString("N");
        var secret = Convert.ToBase64String(RandomNumberGenerator.GetBytes(32));
        await fixture.InDatabase(async db =>
        {
            var now = DateTime.UtcNow;
            var station = new Station { StationCode = "C" + Guid.NewGuid().ToString("N")[..8],
                StationName = "Charge", Address = "Test", QrIdentifier = Guid.NewGuid().ToString("N"),
                OperationalStatus = StationOperationalStatus.Active, ConnectionStatus = StationConnectionStatus.Online,
                LastSeenAt = now, CreatedAt = now };
            db.Stations.Add(station); await db.SaveChangesAsync(); stationId = station.StationId;
            var slot = new Slot { StationId = stationId, SlotNumber = 1,
                OperationalStatus = SlotOperationalStatus.Available, DoorStatus = SlotDoorStatus.Closed,
                LockStatus = SlotLockStatus.Locked, CreatedAt = now };
            db.Slots.Add(slot); await db.SaveChangesAsync(); slotId = slot.SlotId;
            var battery = new Battery { SerialNumber = "C" + Guid.NewGuid().ToString("N")[..12],
                Soc = 40, Soh = 90, Temperature = 27, LastTelemetryAt = now,
                OperationalStatus = BatteryOperationalStatus.Normal, LocationType = BatteryLocationType.Slot,
                CurrentSlotId = slotId, CreatedAt = now };
            db.Batteries.Add(battery); await db.SaveChangesAsync(); batteryId = battery.BatteryId;
            db.StationCredentials.Add(new StationCredential { StationId = stationId, KeyIdentifier = keyId,
                SecretHash = SHA256.HashData(Encoding.UTF8.GetBytes(secret)), CreatedAt = now });
            await db.SaveChangesAsync();
        });
        using var simulator = fixture.CreateClient(new() { BaseAddress = new Uri("https://localhost") });
        simulator.DefaultRequestHeaders.Add("X-Station-Key-Id", keyId);
        simulator.DefaultRequestHeaders.Add("X-Station-Secret", secret);
        var idemKey = Guid.NewGuid().ToString("N");
        using var startMessage = new HttpRequestMessage(HttpMethod.Post, "/api/charging-requests")
        { Content = JsonContent.Create(new { batteryId, slotId }) };
        startMessage.Headers.Add("Idempotency-Key", idemKey);
        var start = await operatorClient.SendAsync(startMessage);
        Assert.Equal(HttpStatusCode.Accepted, start.StatusCode);
        var startCommandId = (await start.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("data").GetProperty("commandId").GetInt64();
        await fixture.InDatabase(async db => Assert.Equal(0,
            await db.ChargingSessions.CountAsync(x => x.BatteryId == batteryId)));
        var poll = await simulator.GetFromJsonAsync<JsonElement>($"/api/simulator/stations/{stationId}/commands");
        Assert.Equal(startCommandId, poll.GetProperty("data")[0].GetProperty("commandId").GetInt64());
        async Task SendAndProcess(string type, long commandId)
        {
            var identifier = Guid.NewGuid().ToString("N");
            var response = await simulator.PostAsJsonAsync($"/api/simulator/stations/{stationId}/events",
                new { version = 1, eventIdentifier = identifier, eventType = type,
                    occurredAt = DateTime.UtcNow, commandId, slotId, batteryId });
            Assert.Equal(HttpStatusCode.Accepted, response.StatusCode);
            for (var attempt = 0; attempt < 30; attempt++)
            {
                using (var scope = fixture.Services.CreateScope())
                    await scope.ServiceProvider.GetRequiredService<StationEventProcessor>().ProcessOneAsync(CancellationToken.None);
                var status = EventProcessingStatus.Pending;
                await fixture.InDatabase(async db => status = await db.StationEvents
                    .Where(x => x.StationId == stationId && x.EventIdentifier == identifier)
                    .Select(x => x.ProcessingStatus).SingleAsync());
                if (status == EventProcessingStatus.Processed) return;
                if (status == EventProcessingStatus.Failed) Assert.Fail($"Event {type} failed.");
                await Task.Delay(100);
            }
            Assert.Fail($"Event {type} remained pending.");
        }
        await SendAndProcess("CHARGING_STARTED", startCommandId);
        long sessionId = 0;
        await fixture.InDatabase(async db =>
        {
            var session = await db.ChargingSessions.SingleAsync(x => x.BatteryId == batteryId);
            sessionId = session.ChargingSessionId;
            Assert.Equal(ChargingSessionStatus.Charging, session.Status);
            Assert.Equal(2, await db.ResourceReservations.CountAsync(x => x.OwnerType == "CHARGING" &&
                x.OwnerId == sessionId && x.ReleasedAt == null));
        });
        var stop = await operatorClient.PostAsJsonAsync($"/api/charging-sessions/{sessionId}/stop",
            new { reason = "Operator request" });
        Assert.Equal(HttpStatusCode.Accepted, stop.StatusCode);
        var stopCommandId = (await stop.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("data").GetProperty("commandId").GetInt64();
        await fixture.InDatabase(async db => Assert.Equal(ChargingSessionStatus.Charging,
            (await db.ChargingSessions.SingleAsync(x => x.ChargingSessionId == sessionId)).Status));
        poll = await simulator.GetFromJsonAsync<JsonElement>($"/api/simulator/stations/{stationId}/commands");
        Assert.Equal(stopCommandId, poll.GetProperty("data")[0].GetProperty("commandId").GetInt64());
        await SendAndProcess("CHARGING_STOPPED", stopCommandId);
        await fixture.InDatabase(async db =>
        {
            var session = await db.ChargingSessions.SingleAsync(x => x.ChargingSessionId == sessionId);
            Assert.Equal(ChargingSessionStatus.Completed, session.Status);
            Assert.NotNull(session.EndedAt);
            db.BatteryTelemetries.AddRange(
                new EBatterySwap.Domain.Entities.BatteryTelemetry { BatteryId = batteryId, Soc = 31,
                    MeasuredAt = session.StartedAt.AddSeconds(-1), ReceivedAt = DateTime.UtcNow, Source = TelemetrySource.Manual },
                new EBatterySwap.Domain.Entities.BatteryTelemetry { BatteryId = batteryId, Soc = 32,
                    MeasuredAt = session.StartedAt, ReceivedAt = DateTime.UtcNow, Source = TelemetrySource.Manual },
                new EBatterySwap.Domain.Entities.BatteryTelemetry { BatteryId = batteryId, Soc = 33,
                    MeasuredAt = session.EndedAt.Value.AddSeconds(1), ReceivedAt = DateTime.UtcNow, Source = TelemetrySource.Manual });
            await db.SaveChangesAsync();
            Assert.Equal(0, await db.ResourceReservations.CountAsync(x => x.OwnerType == "CHARGING" &&
                x.OwnerId == sessionId && x.ReleasedAt == null));
        });
        var measurements = await operatorClient.GetFromJsonAsync<JsonElement>($"/api/charging-sessions/{sessionId}/telemetry");
        Assert.Equal(1, measurements.GetProperty("data").GetProperty("totalCount").GetInt32());
        Assert.Equal(32, measurements.GetProperty("data").GetProperty("items")[0].GetProperty("soc").GetDecimal());
    }
}
