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

public sealed class Stage4TwoBatterySwapTests(ApiFixture fixture) : IClassFixture<ApiFixture>
{
    [Fact]
    public async Task Two_batteries_are_exchanged_sequentially()
    {
        using var customer = fixture.CreateClient(new() { BaseAddress = new Uri("https://localhost") });
        var email = $"{Guid.NewGuid():N}@example.test";
        var registered = await customer.PostAsJsonAsync("/api/auth/register",
            new { email, password = "Password_123456!", fullName = "Customer" });
        var userId = (await registered.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("data").GetProperty("userId").GetInt64();
        var login = await customer.PostAsJsonAsync("/api/auth/login", new { email, password = "Password_123456!" });
        customer.DefaultRequestHeaders.Authorization = new System.Net.Http.Headers.AuthenticationHeaderValue("Bearer",
            (await login.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("data").GetProperty("accessToken").GetString());
        var vehicle = await customer.PostAsJsonAsync("/api/vehicles", new
        { licensePlate = "D" + Guid.NewGuid().ToString("N")[..10], modelName = "Dual", batteryCapacityCount = 2 });
        var vehicleId = (await vehicle.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("data").GetProperty("vehicleId").GetInt64();
        long stationId = 0;
        var returnIds = new long[2]; var issueIds = new long[2];
        var returnSlots = new long[2]; var issueSlots = new long[2];
        var keyId = Guid.NewGuid().ToString("N");
        var secret = Convert.ToBase64String(RandomNumberGenerator.GetBytes(32));
        await fixture.InDatabase(async db =>
        {
            var now = DateTime.UtcNow;
            var station = new Station { StationCode = "D" + Guid.NewGuid().ToString("N")[..8],
                StationName = "Dual swap", Address = "Test", QrIdentifier = Guid.NewGuid().ToString("N"),
                OperationalStatus = StationOperationalStatus.Active, ConnectionStatus = StationConnectionStatus.Online,
                LastSeenAt = now, CreatedAt = now };
            db.Stations.Add(station); await db.SaveChangesAsync(); stationId = station.StationId;
            for (var i = 0; i < 4; i++)
            {
                var slot = new Slot { StationId = stationId, SlotNumber = (short)(i + 1),
                    OperationalStatus = SlotOperationalStatus.Available, DoorStatus = SlotDoorStatus.Closed,
                    LockStatus = SlotLockStatus.Locked, CreatedAt = now };
                db.Slots.Add(slot); await db.SaveChangesAsync();
                if (i < 2) returnSlots[i] = slot.SlotId;
                else issueSlots[i - 2] = slot.SlotId;
            }
            for (var i = 0; i < 2; i++)
            {
                var returned = new Battery { SerialNumber = "R" + Guid.NewGuid().ToString("N")[..12],
                    Soc = 20, Soh = 90, Temperature = 27, LastTelemetryAt = now,
                    OperationalStatus = BatteryOperationalStatus.Normal, LocationType = BatteryLocationType.Vehicle,
                    CreatedAt = now };
                var issued = new Battery { SerialNumber = "I" + Guid.NewGuid().ToString("N")[..12],
                    Soc = 93 - i, Soh = 92, Temperature = 28, LastTelemetryAt = now,
                    OperationalStatus = BatteryOperationalStatus.Normal, LocationType = BatteryLocationType.Slot,
                    CurrentSlotId = issueSlots[i], CreatedAt = now };
                db.Batteries.AddRange(returned, issued); await db.SaveChangesAsync();
                returnIds[i] = returned.BatteryId; issueIds[i] = issued.BatteryId;
                db.BatteryAssignments.Add(new BatteryAssignment { BatteryId = returned.BatteryId,
                    VehicleId = vehicleId, AssignmentSource = AssignmentSource.InitialHandover,
                    AssignedAt = now, RecordedByUserId = userId });
            }
            db.StationCredentials.Add(new StationCredential { StationId = stationId, KeyIdentifier = keyId,
                SecretHash = SHA256.HashData(Encoding.UTF8.GetBytes(secret)), CreatedAt = now });
            await db.SaveChangesAsync();
        });
        using var simulator = fixture.CreateClient(new() { BaseAddress = new Uri("https://localhost") });
        simulator.DefaultRequestHeaders.Add("X-Station-Key-Id", keyId);
        simulator.DefaultRequestHeaders.Add("X-Station-Secret", secret);
        using var message = new HttpRequestMessage(HttpMethod.Post, "/api/swaps")
        { Content = JsonContent.Create(new { vehicleId, stationId, returnedBatteryIds = returnIds }) };
        message.Headers.Add("Idempotency-Key", Guid.NewGuid().ToString("N"));
        var created = await customer.SendAsync(message);
        Assert.Equal(HttpStatusCode.Accepted, created.StatusCode);
        var sessionId = (await created.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("data").GetProperty("swapSessionId").GetInt64();
        await fixture.InDatabase(async db => Assert.Equal(1, await db.StationCommands.CountAsync(c =>
            c.CommandType == "UNLOCK_DOOR" && db.SwapItems.Any(i => i.SwapItemId == c.SwapItemId && i.SwapSessionId == sessionId))));

        async Task<long> Poll(string type, long slotId)
        {
            var response = await simulator.GetFromJsonAsync<JsonElement>($"/api/simulator/stations/{stationId}/commands");
            // Completed item one may already trigger automatic charging while item two proceeds.
            var command = Assert.Single(response.GetProperty("data").EnumerateArray().Where(c =>
                c.GetProperty("commandType").GetString() == type &&
                c.GetProperty("slotId").GetInt64() == slotId));
            return command.GetProperty("commandId").GetInt64();
        }
        async Task Event(string type, long? commandId, long? slotId, long? batteryId, object? payload = null)
        {
            var eventIdentifier = Guid.NewGuid().ToString("N");
            var response = await simulator.PostAsJsonAsync($"/api/simulator/stations/{stationId}/events",
                new { version = 1, eventIdentifier, eventType = type, occurredAt = DateTime.UtcNow,
                    commandId, slotId, batteryId, payload });
            Assert.Equal(HttpStatusCode.Accepted, response.StatusCode);
            for (var attempt = 0; attempt < 30; attempt++)
            {
                using (var scope = fixture.Services.CreateScope())
                    await scope.ServiceProvider.GetRequiredService<StationEventProcessor>().ProcessOneAsync(CancellationToken.None);
                var status = EventProcessingStatus.Pending;
                await fixture.InDatabase(async db => status = await db.StationEvents
                    .Where(x => x.StationId == stationId && x.EventIdentifier == eventIdentifier)
                    .Select(x => x.ProcessingStatus).SingleAsync());
                if (status == EventProcessingStatus.Processed) return;
                if (status == EventProcessingStatus.Failed) Assert.Fail($"Event {type} failed.");
                await Task.Delay(100);
            }
            Assert.Fail($"Event {type} remained pending.");
        }
        async Task CompleteItem(int i)
        {
            var unlockReturn = await Poll("UNLOCK_DOOR", returnSlots[i]);
            await Event("COMMAND_SUCCEEDED", unlockReturn, null, null);
            await Event("DOOR_STATE", null, returnSlots[i], null, new { version = 1, status = "OPEN" });
            await Event("LOCK_STATE", null, returnSlots[i], null, new { version = 1, status = "UNLOCKED" });
            await Event("BATTERY_RETURNED", unlockReturn, returnSlots[i], returnIds[i]);
            await fixture.InDatabase(async db => Assert.Equal(1,
                await db.BatteryAssignments.CountAsync(x => x.BatteryId == returnIds[i] && x.EndedAt == null)));
            var lockReturn = await Poll("LOCK_DOOR", returnSlots[i]);
            await Event("COMMAND_SUCCEEDED", lockReturn, null, null);
            await Event("DOOR_STATE", null, returnSlots[i], null, new { version = 1, status = "CLOSED" });
            await Event("LOCK_STATE", null, returnSlots[i], null, new { version = 1, status = "LOCKED" });
            var unlockIssue = await Poll("UNLOCK_DOOR", issueSlots[i]);
            await Event("COMMAND_SUCCEEDED", unlockIssue, null, null);
            await Event("DOOR_STATE", null, issueSlots[i], null, new { version = 1, status = "OPEN" });
            await Event("LOCK_STATE", null, issueSlots[i], null, new { version = 1, status = "UNLOCKED" });
            await Event("BATTERY_ISSUED", unlockIssue, issueSlots[i], issueIds[i]);
            var lockIssue = await Poll("LOCK_DOOR", issueSlots[i]);
            await Event("COMMAND_SUCCEEDED", lockIssue, null, null);
            await Event("DOOR_STATE", null, issueSlots[i], null, new { version = 1, status = "CLOSED" });
            await Event("LOCK_STATE", null, issueSlots[i], null, new { version = 1, status = "LOCKED" });
        }
        await CompleteItem(0);
        await fixture.InDatabase(async db =>
        {
            var items = await db.SwapItems.Where(x => x.SwapSessionId == sessionId)
                .OrderBy(x => x.SequenceNumber).ToListAsync();
            Assert.Equal(SwapItemStatus.Completed, items[0].Status);
            Assert.Equal(SwapItemStatus.Pending, items[1].Status);
            Assert.Equal(SwapSessionStatus.InProgress,
                (await db.SwapSessions.SingleAsync(x => x.SwapSessionId == sessionId)).Status);
        });
        await CompleteItem(1);
        await fixture.InDatabase(async db =>
        {
            Assert.Equal(SwapSessionStatus.Completed,
                (await db.SwapSessions.SingleAsync(x => x.SwapSessionId == sessionId)).Status);
            Assert.Equal(2, await db.SwapItems.CountAsync(x => x.SwapSessionId == sessionId && x.Status == SwapItemStatus.Completed));
            Assert.Equal(0, await db.ResourceReservations.CountAsync(x => x.OwnerType == "SWAP" && x.OwnerId == sessionId && x.ReleasedAt == null));
            Assert.Equal(2, await db.BatteryAssignments.CountAsync(x => x.VehicleId == vehicleId && x.EndedAt == null));
        });
    }
}
