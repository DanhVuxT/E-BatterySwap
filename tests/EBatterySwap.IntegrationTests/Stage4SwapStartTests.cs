using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using EBatterySwap.Domain.Entities;
using EBatterySwap.Domain.Enums;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using EBatterySwap.Infrastructure.BackgroundJobs;
using System.Security.Cryptography;
using System.Text;
using Xunit;

namespace EBatterySwap.IntegrationTests;

public sealed class Stage4SwapStartTests(ApiFixture fixture) : IClassFixture<ApiFixture>
{
    [Fact]
    public async Task Swap_reserves_all_resources_before_command_and_can_cancel_before_delivery()
    {
        using var client = fixture.CreateClient(new() { BaseAddress = new Uri("https://localhost") });
        var email = $"{Guid.NewGuid():N}@example.test";
        var registered = await client.PostAsJsonAsync("/api/auth/register",
            new { email, password = "Password_123456!", fullName = "Customer" });
        var userId = (await registered.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("data").GetProperty("userId").GetInt64();
        var login = await client.PostAsJsonAsync("/api/auth/login", new { email, password = "Password_123456!" });
        client.DefaultRequestHeaders.Authorization = new System.Net.Http.Headers.AuthenticationHeaderValue("Bearer",
            (await login.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("data").GetProperty("accessToken").GetString());
        var vehicleResponse = await client.PostAsJsonAsync("/api/vehicles",
            new { licensePlate = "S" + Guid.NewGuid().ToString("N")[..10], modelName = "Single", batteryCapacityCount = 1 });
        var vehicleId = (await vehicleResponse.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("data").GetProperty("vehicleId").GetInt64();
        long stationId = 0, returnId = 0, issueId = 0, returnSlotId = 0, issueSlotId = 0;
        await fixture.InDatabase(async db =>
        {
            var now = DateTime.UtcNow;
            var station = new Station { StationCode = "S" + Guid.NewGuid().ToString("N")[..8],
                StationName = "Swap", Address = "Test", QrIdentifier = Guid.NewGuid().ToString("N"),
                OperationalStatus = StationOperationalStatus.Active, ConnectionStatus = StationConnectionStatus.Online,
                LastSeenAt = now, CreatedAt = now };
            db.Stations.Add(station); await db.SaveChangesAsync(); stationId = station.StationId;
            var receive = new Slot { StationId = stationId, SlotNumber = 1,
                DoorStatus = SlotDoorStatus.Closed, LockStatus = SlotLockStatus.Locked,
                OperationalStatus = SlotOperationalStatus.Available, CreatedAt = now };
            var dispense = new Slot { StationId = stationId, SlotNumber = 2,
                DoorStatus = SlotDoorStatus.Closed, LockStatus = SlotLockStatus.Locked,
                OperationalStatus = SlotOperationalStatus.Available, CreatedAt = now };
            db.Slots.AddRange(receive, dispense); await db.SaveChangesAsync();
            returnSlotId = receive.SlotId; issueSlotId = dispense.SlotId;
            var returned = new Battery { SerialNumber = "R" + Guid.NewGuid().ToString("N")[..12],
                Soc = 10, Soh = 90, Temperature = 28, LastTelemetryAt = now,
                OperationalStatus = BatteryOperationalStatus.Normal, LocationType = BatteryLocationType.Vehicle,
                CreatedAt = now };
            var issued = new Battery { SerialNumber = "I" + Guid.NewGuid().ToString("N")[..12],
                Soc = 92, Soh = 91, Temperature = 29, LastTelemetryAt = now,
                OperationalStatus = BatteryOperationalStatus.Normal, LocationType = BatteryLocationType.Slot,
                CurrentSlotId = issueSlotId, CreatedAt = now };
            db.Batteries.AddRange(returned, issued); await db.SaveChangesAsync();
            returnId = returned.BatteryId; issueId = issued.BatteryId;
            db.BatteryAssignments.Add(new BatteryAssignment { BatteryId = returnId, VehicleId = vehicleId,
                AssignmentSource = AssignmentSource.InitialHandover, AssignedAt = now, RecordedByUserId = userId });
            await db.SaveChangesAsync();
        });
        var key = Guid.NewGuid().ToString("N");
        async Task<HttpResponseMessage> Create(long batteryId, string requestKey)
        {
            using var message = new HttpRequestMessage(HttpMethod.Post, "/api/swaps")
            { Content = JsonContent.Create(new { vehicleId, stationId, returnedBatteryIds = new[] { batteryId } }) };
            message.Headers.Add("Idempotency-Key", requestKey);
            return await client.SendAsync(message);
        }
        var created = await Create(returnId, key);
        Assert.Equal(HttpStatusCode.Accepted, created.StatusCode);
        var sessionId = (await created.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("data").GetProperty("swapSessionId").GetInt64();
        var retry = await Create(returnId, key);
        Assert.Equal(HttpStatusCode.Accepted, retry.StatusCode);
        Assert.Equal(sessionId, (await retry.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("data").GetProperty("swapSessionId").GetInt64());
        await fixture.InDatabase(async db =>
        {
            var item = await db.SwapItems.SingleAsync(x => x.SwapSessionId == sessionId);
            var plan = await db.SwapItemPlans.SingleAsync(x => x.SwapItemId == item.SwapItemId);
            Assert.Null(item.ReturnedBatteryId); Assert.Null(item.IssuedBatteryId);
            Assert.Equal(returnId, plan.ExpectedReturnedBatteryId);
            Assert.Equal(issueId, plan.PlannedIssuedBatteryId);
            Assert.Equal(returnSlotId, plan.PlannedReturnSlotId);
            Assert.Equal(issueSlotId, plan.PlannedIssueSlotId);
            Assert.Equal(6, await db.ResourceReservations.CountAsync(x => x.OwnerId == sessionId && x.ReleasedAt == null));
            Assert.Equal(1, await db.StationCommands.CountAsync(x => x.SwapItemId == item.SwapItemId && x.Status == StationCommandStatus.Pending));
        });
        Assert.Equal(HttpStatusCode.OK, (await client.PostAsync($"/api/swaps/{sessionId}/cancel", null)).StatusCode);
        await fixture.InDatabase(async db =>
        {
            Assert.Equal(SwapSessionStatus.Cancelled, (await db.SwapSessions.SingleAsync(x => x.SwapSessionId == sessionId)).Status);
            Assert.Equal(0, await db.ResourceReservations.CountAsync(x => x.OwnerId == sessionId && x.ReleasedAt == null));
            Assert.Equal(BatteryLocationType.Vehicle, (await db.Batteries.SingleAsync(x => x.BatteryId == returnId)).LocationType);
        });

        var second = await Create(returnId, Guid.NewGuid().ToString("N"));
        Assert.Equal(HttpStatusCode.Accepted, second.StatusCode);
        var liveId = (await second.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("data").GetProperty("swapSessionId").GetInt64();
        var keyId = Guid.NewGuid().ToString("N");
        var secret = Convert.ToBase64String(RandomNumberGenerator.GetBytes(32));
        await fixture.InDatabase(async db =>
        {
            db.StationCredentials.Add(new StationCredential { StationId = stationId, KeyIdentifier = keyId,
                SecretHash = SHA256.HashData(Encoding.UTF8.GetBytes(secret)), CreatedAt = DateTime.UtcNow });
            await db.SaveChangesAsync();
        });
        using var simulator = fixture.CreateClient(new() { BaseAddress = new Uri("https://localhost") });
        simulator.DefaultRequestHeaders.Add("X-Station-Key-Id", keyId);
        simulator.DefaultRequestHeaders.Add("X-Station-Secret", secret);
        async Task<long> PollCommand(string expectedType, long expectedSlot)
        {
            var response = await simulator.GetFromJsonAsync<JsonElement>($"/api/simulator/stations/{stationId}/commands");
            var commands = response.GetProperty("data");
            Assert.Single(commands.EnumerateArray());
            var command = commands[0];
            Assert.Equal(expectedType, command.GetProperty("commandType").GetString());
            Assert.Equal(expectedSlot, command.GetProperty("slotId").GetInt64());
            return command.GetProperty("commandId").GetInt64();
        }
        async Task SendEvent(string type, long? commandId, long? slotId, long? batteryId, object? payload = null)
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
        var unlockReturn = await PollCommand("UNLOCK_DOOR", returnSlotId);
        Assert.Equal(HttpStatusCode.Conflict, (await client.PostAsync($"/api/swaps/{liveId}/cancel", null)).StatusCode);
        await SendEvent("COMMAND_SUCCEEDED", unlockReturn, null, null);
        await SendEvent("DOOR_STATE", null, returnSlotId, null, new { version = 1, status = "OPEN" });
        await SendEvent("LOCK_STATE", null, returnSlotId, null, new { version = 1, status = "UNLOCKED" });
        await SendEvent("BATTERY_RETURNED", unlockReturn, returnSlotId, returnId);
        await fixture.InDatabase(async db =>
        {
            Assert.Equal(BatteryLocationType.Slot, (await db.Batteries.SingleAsync(x => x.BatteryId == returnId)).LocationType);
            Assert.Equal(1, await db.BatteryAssignments.CountAsync(x => x.BatteryId == returnId && x.EndedAt == null));
        });
        var lockReturn = await PollCommand("LOCK_DOOR", returnSlotId);
        await SendEvent("COMMAND_SUCCEEDED", lockReturn, null, null);
        await SendEvent("DOOR_STATE", null, returnSlotId, null, new { version = 1, status = "CLOSED" });
        await SendEvent("LOCK_STATE", null, returnSlotId, null, new { version = 1, status = "LOCKED" });
        var unlockIssue = await PollCommand("UNLOCK_DOOR", issueSlotId);
        await SendEvent("COMMAND_SUCCEEDED", unlockIssue, null, null);
        await SendEvent("DOOR_STATE", null, issueSlotId, null, new { version = 1, status = "OPEN" });
        await SendEvent("LOCK_STATE", null, issueSlotId, null, new { version = 1, status = "UNLOCKED" });
        await SendEvent("BATTERY_ISSUED", unlockIssue, issueSlotId, issueId);
        await fixture.InDatabase(async db =>
        {
            Assert.Equal(0, await db.BatteryAssignments.CountAsync(x => x.BatteryId == returnId && x.EndedAt == null));
            Assert.Equal(1, await db.BatteryAssignments.CountAsync(x => x.BatteryId == issueId && x.EndedAt == null));
            Assert.Equal(BatteryLocationType.Vehicle, (await db.Batteries.SingleAsync(x => x.BatteryId == issueId)).LocationType);
        });
        var lockIssue = await PollCommand("LOCK_DOOR", issueSlotId);
        await SendEvent("COMMAND_SUCCEEDED", lockIssue, null, null);
        await SendEvent("DOOR_STATE", null, issueSlotId, null, new { version = 1, status = "CLOSED" });
        await SendEvent("LOCK_STATE", null, issueSlotId, null, new { version = 1, status = "LOCKED" });
        await fixture.InDatabase(async db =>
        {
            Assert.Equal(SwapSessionStatus.Completed, (await db.SwapSessions.SingleAsync(x => x.SwapSessionId == liveId)).Status);
            Assert.Equal(0, await db.ResourceReservations.CountAsync(x => x.OwnerType == "SWAP" && x.OwnerId == liveId && x.ReleasedAt == null));
        });
        using (var scope = fixture.Services.CreateScope())
            await scope.ServiceProvider.GetRequiredService<AutoChargingSweep>().RunOnceAsync(CancellationToken.None);
        await fixture.InDatabase(async db =>
        {
            Assert.Equal(1, await db.StationCommands.CountAsync(x => x.StationId == stationId &&
                x.SlotId == returnSlotId && x.CommandType == "START_CHARGING"));
            Assert.Equal(0, await db.ChargingSessions.CountAsync(x => x.BatteryId == returnId));
        });
    }
}
