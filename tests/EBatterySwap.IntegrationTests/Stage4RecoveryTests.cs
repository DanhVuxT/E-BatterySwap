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

public sealed class Stage4RecoveryTests(ApiFixture fixture) : IClassFixture<ApiFixture>
{
    [Fact]
    public async Task Timeouts_keep_physical_state_and_snapshot_mismatch_raises_deduplicated_alert()
    {
        long stationId = 0, slotId = 0, commandId = 0;
        var keyId = Guid.NewGuid().ToString("N");
        var secret = Convert.ToBase64String(RandomNumberGenerator.GetBytes(32));
        await fixture.InDatabase(async db =>
        {
            var now = DateTime.UtcNow;
            var station = new Station { StationCode = "X" + Guid.NewGuid().ToString("N")[..8],
                StationName = "Recovery", Address = "Test", QrIdentifier = Guid.NewGuid().ToString("N"),
                OperationalStatus = StationOperationalStatus.Active, ConnectionStatus = StationConnectionStatus.Online,
                LastSeenAt = now.AddMinutes(-2), CreatedAt = now.AddDays(-1) };
            db.Stations.Add(station); await db.SaveChangesAsync(); stationId = station.StationId;
            var slot = new Slot { StationId = stationId, SlotNumber = 1,
                DoorStatus = SlotDoorStatus.Closed, LockStatus = SlotLockStatus.Locked,
                OperationalStatus = SlotOperationalStatus.Available, CreatedAt = now.AddDays(-1) };
            db.Slots.Add(slot); await db.SaveChangesAsync(); slotId = slot.SlotId;
            var command = new StationCommand { StationId = stationId, CommandType = "REQUEST_SNAPSHOT",
                Payload = "{\"version\":1}", Status = StationCommandStatus.Sent,
                CreatedAt = now.AddMinutes(-2), SentAt = now.AddMinutes(-1) };
            db.StationCommands.Add(command); await db.SaveChangesAsync(); commandId = command.CommandId;
            db.CommandDeliveries.Add(new CommandDelivery { CommandId = commandId,
                AttemptCount = 1, ClaimToken = Guid.NewGuid(),
                LastClaimedAt = now.AddMinutes(-1), LeaseUntil = now.AddSeconds(-30),
                DeadlineAt = now.AddSeconds(-1) });
            db.StationCredentials.Add(new StationCredential { StationId = stationId, KeyIdentifier = keyId,
                SecretHash = SHA256.HashData(Encoding.UTF8.GetBytes(secret)), CreatedAt = now });
            await db.SaveChangesAsync();
        });
        using (var scope = fixture.Services.CreateScope())
        {
            var sweep = scope.ServiceProvider.GetRequiredService<MonitoringSweep>();
            await sweep.RunOnceAsync(CancellationToken.None);
            await sweep.RunOnceAsync(CancellationToken.None);
        }
        await fixture.InDatabase(async db =>
        {
            Assert.Equal(StationCommandStatus.Timeout,
                (await db.StationCommands.SingleAsync(x => x.CommandId == commandId)).Status);
            Assert.Equal(StationConnectionStatus.Offline,
                (await db.Stations.SingleAsync(x => x.StationId == stationId)).ConnectionStatus);
            Assert.Equal(1, await db.Alerts.CountAsync(x => x.StationId == stationId && x.AlertType == "CommandTimeout"));
            Assert.Equal(1, await db.Alerts.CountAsync(x => x.StationId == stationId && x.AlertType == "Offline"));
            Assert.Equal(SlotDoorStatus.Closed,
                (await db.Slots.SingleAsync(x => x.SlotId == slotId)).DoorStatus);
        });
        using var simulator = fixture.CreateClient(new() { BaseAddress = new Uri("https://localhost") });
        simulator.DefaultRequestHeaders.Add("X-Station-Key-Id", keyId);
        simulator.DefaultRequestHeaders.Add("X-Station-Secret", secret);
        var snapshotId = Guid.NewGuid().ToString("N");
        var response = await simulator.PostAsJsonAsync($"/api/simulator/stations/{stationId}/snapshots",
            new { version = 1, eventIdentifier = snapshotId, occurredAt = DateTime.UtcNow,
                slots = new[] { new { slotId, doorStatus = "OPEN", lockStatus = "UNLOCKED", batteryId = (long?)null } } });
        Assert.Equal(HttpStatusCode.Accepted, response.StatusCode);
        for (var attempt = 0; attempt < 30; attempt++)
        {
            using (var scope = fixture.Services.CreateScope())
                await scope.ServiceProvider.GetRequiredService<StationEventProcessor>().ProcessOneAsync(CancellationToken.None);
            var status = EventProcessingStatus.Pending;
            await fixture.InDatabase(async db => status = await db.StationEvents
                .Where(x => x.StationId == stationId && x.EventIdentifier == snapshotId)
                .Select(x => x.ProcessingStatus).SingleAsync());
            if (status == EventProcessingStatus.Processed) break;
            if (status == EventProcessingStatus.Failed) Assert.Fail("Snapshot processing failed.");
            await Task.Delay(100);
        }
        await fixture.InDatabase(async db =>
        {
            Assert.Equal(1, await db.Alerts.CountAsync(x => x.StationId == stationId &&
                x.AlertType == "SwapNeedsReconciliation"));
            Assert.Equal(SlotDoorStatus.Closed,
                (await db.Slots.SingleAsync(x => x.SlotId == slotId)).DoorStatus);
        });
    }
}
