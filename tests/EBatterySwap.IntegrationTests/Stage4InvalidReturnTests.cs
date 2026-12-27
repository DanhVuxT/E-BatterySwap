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

public sealed class Stage4InvalidReturnTests(ApiFixture fixture) : IClassFixture<ApiFixture>
{
    [Fact]
    public async Task Unexpected_return_records_physical_battery_and_keeps_usage_rights_for_reconciliation()
    {
        long stationId = 0, returnSlotId = 0, wrongBatteryId = 0, sessionId = 0, commandId = 0;
        var keyId = Guid.NewGuid().ToString("N");
        var secret = Convert.ToBase64String(RandomNumberGenerator.GetBytes(32));
        await fixture.InDatabase(async db =>
        {
            var now = DateTime.UtcNow;
            var role = await db.Roles.SingleAsync(x => x.RoleCode == "CUSTOMER");
            var user = new User { RoleId = role.RoleId, Email = $"{Guid.NewGuid():N}@example.test",
                FullName = "Customer", PasswordHash = "not-used", Status = UserStatus.Active, CreatedAt = now };
            db.Users.Add(user); await db.SaveChangesAsync();
            var vehicle = new Vehicle { UserId = user.UserId, LicensePlate = "W" + Guid.NewGuid().ToString("N")[..10],
                ModelName = "Test", BatteryCapacityCount = 1, Status = VehicleStatus.Active, CreatedAt = now };
            db.Vehicles.Add(vehicle); await db.SaveChangesAsync();
            var station = new Station { StationCode = "W" + Guid.NewGuid().ToString("N")[..8],
                StationName = "Wrong return", Address = "Test", QrIdentifier = Guid.NewGuid().ToString("N"),
                OperationalStatus = StationOperationalStatus.Active, ConnectionStatus = StationConnectionStatus.Online,
                LastSeenAt = now, CreatedAt = now };
            db.Stations.Add(station); await db.SaveChangesAsync(); stationId = station.StationId;
            var returnSlot = new Slot { StationId = stationId, SlotNumber = 1,
                DoorStatus = SlotDoorStatus.Open, LockStatus = SlotLockStatus.Unlocked,
                OperationalStatus = SlotOperationalStatus.Available, CreatedAt = now };
            var issueSlot = new Slot { StationId = stationId, SlotNumber = 2,
                DoorStatus = SlotDoorStatus.Closed, LockStatus = SlotLockStatus.Locked,
                OperationalStatus = SlotOperationalStatus.Available, CreatedAt = now };
            db.Slots.AddRange(returnSlot, issueSlot); await db.SaveChangesAsync(); returnSlotId = returnSlot.SlotId;
            var expected = new Battery { SerialNumber = "E" + Guid.NewGuid().ToString("N")[..12],
                OperationalStatus = BatteryOperationalStatus.Normal, LocationType = BatteryLocationType.Vehicle, CreatedAt = now };
            var wrong = new Battery { SerialNumber = "W" + Guid.NewGuid().ToString("N")[..12],
                OperationalStatus = BatteryOperationalStatus.Normal, LocationType = BatteryLocationType.Vehicle, CreatedAt = now };
            var issued = new Battery { SerialNumber = "I" + Guid.NewGuid().ToString("N")[..12],
                OperationalStatus = BatteryOperationalStatus.Normal, LocationType = BatteryLocationType.Slot,
                CurrentSlotId = issueSlot.SlotId, CreatedAt = now };
            db.Batteries.AddRange(expected, wrong, issued); await db.SaveChangesAsync(); wrongBatteryId = wrong.BatteryId;
            db.BatteryAssignments.Add(new BatteryAssignment { BatteryId = expected.BatteryId,
                VehicleId = vehicle.VehicleId, AssignmentSource = AssignmentSource.InitialHandover, AssignedAt = now });
            var session = new SwapSession { VehicleId = vehicle.VehicleId, StationId = stationId,
                RequestedBatteryCount = 1, Status = SwapSessionStatus.InProgress, StartedAt = now };
            db.SwapSessions.Add(session); await db.SaveChangesAsync(); sessionId = session.SwapSessionId;
            var item = new SwapItem { SwapSessionId = sessionId, SequenceNumber = 1,
                Status = SwapItemStatus.Pending, CreatedAt = now };
            db.SwapItems.Add(item); await db.SaveChangesAsync();
            db.SwapItemPlans.Add(new SwapItemPlan { SwapItemId = item.SwapItemId,
                ExpectedReturnedBatteryId = expected.BatteryId, PlannedIssuedBatteryId = issued.BatteryId,
                PlannedReturnSlotId = returnSlot.SlotId, PlannedIssueSlotId = issueSlot.SlotId, CreatedAt = now });
            var command = new StationCommand { StationId = stationId, SlotId = returnSlot.SlotId,
                SwapItemId = item.SwapItemId, CommandType = "UNLOCK_DOOR", Status = StationCommandStatus.Sent,
                CreatedAt = now.AddSeconds(-1), SentAt = now };
            db.StationCommands.Add(command); await db.SaveChangesAsync(); commandId = command.CommandId;
            db.StationCredentials.Add(new StationCredential { StationId = stationId, KeyIdentifier = keyId,
                SecretHash = SHA256.HashData(Encoding.UTF8.GetBytes(secret)), CreatedAt = now });
            await db.SaveChangesAsync();
        });
        using var simulator = fixture.CreateClient(new() { BaseAddress = new Uri("https://localhost") });
        simulator.DefaultRequestHeaders.Add("X-Station-Key-Id", keyId);
        simulator.DefaultRequestHeaders.Add("X-Station-Secret", secret);
        var identifier = Guid.NewGuid().ToString("N");
        Assert.Equal(HttpStatusCode.Accepted,
            (await simulator.PostAsJsonAsync($"/api/simulator/stations/{stationId}/events",
                new { version = 1, eventIdentifier = identifier, eventType = "BATTERY_RETURNED",
                    occurredAt = DateTime.UtcNow, commandId, slotId = returnSlotId, batteryId = wrongBatteryId })).StatusCode);
        for (var attempt = 0; attempt < 30; attempt++)
        {
            using (var scope = fixture.Services.CreateScope())
                await scope.ServiceProvider.GetRequiredService<StationEventProcessor>().ProcessOneAsync(CancellationToken.None);
            var status = EventProcessingStatus.Pending;
            await fixture.InDatabase(async db => status = await db.StationEvents
                .Where(x => x.StationId == stationId && x.EventIdentifier == identifier)
                .Select(x => x.ProcessingStatus).SingleAsync());
            if (status == EventProcessingStatus.Processed) break;
            if (status == EventProcessingStatus.Failed) Assert.Fail("Unexpected return event was rejected.");
            await Task.Delay(100);
        }
        await fixture.InDatabase(async db =>
        {
            var wrong = await db.Batteries.SingleAsync(x => x.BatteryId == wrongBatteryId);
            Assert.Equal(BatteryLocationType.Slot, wrong.LocationType);
            Assert.Equal(returnSlotId, wrong.CurrentSlotId);
            Assert.Equal(1, await db.BatteryAssignments.CountAsync(x => x.VehicleId ==
                db.SwapSessions.Where(s => s.SwapSessionId == sessionId).Select(s => s.VehicleId).Single() && x.EndedAt == null));
            Assert.Equal(SwapSessionStatus.InProgress,
                (await db.SwapSessions.SingleAsync(x => x.SwapSessionId == sessionId)).Status);
            Assert.Equal(1, await db.Alerts.CountAsync(x => x.StationId == stationId && x.AlertType == "InvalidBatteryReturn"));
        });
    }
}
