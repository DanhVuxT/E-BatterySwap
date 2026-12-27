using System.Net;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text;
using EBatterySwap.Domain.Entities;
using EBatterySwap.Domain.Enums;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace EBatterySwap.IntegrationTests;

public sealed class Stage4SimulatorIdentityTests(ApiFixture fixture) : IClassFixture<ApiFixture>
{
    [Fact]
    public async Task Station_key_is_scoped_and_heartbeat_changes_connection_only()
    {
        long stationA = 0, stationB = 0;
        var keyId = Guid.NewGuid().ToString("N");
        var secret = Convert.ToBase64String(RandomNumberGenerator.GetBytes(32));
        await fixture.InDatabase(async db =>
        {
            var a = new Station { StationCode = "A" + Guid.NewGuid().ToString("N")[..8],
                StationName = "A", Address = "A", QrIdentifier = Guid.NewGuid().ToString("N"),
                OperationalStatus = StationOperationalStatus.Maintenance, ConnectionStatus = StationConnectionStatus.Offline,
                CreatedAt = DateTime.UtcNow };
            var b = new Station { StationCode = "B" + Guid.NewGuid().ToString("N")[..8],
                StationName = "B", Address = "B", QrIdentifier = Guid.NewGuid().ToString("N"),
                OperationalStatus = StationOperationalStatus.Active, ConnectionStatus = StationConnectionStatus.Offline,
                CreatedAt = DateTime.UtcNow };
            db.Stations.AddRange(a, b);
            await db.SaveChangesAsync(); stationA = a.StationId; stationB = b.StationId;
            db.StationCredentials.Add(new StationCredential { StationId = stationA, KeyIdentifier = keyId,
                SecretHash = SHA256.HashData(Encoding.UTF8.GetBytes(secret)), CreatedAt = DateTime.UtcNow });
            await db.SaveChangesAsync();
        });
        using var client = fixture.CreateClient(new() { BaseAddress = new Uri("https://localhost") });
        var body = new { version = 1, occurredAt = DateTime.UtcNow };
        Assert.Equal(HttpStatusCode.Unauthorized,
            (await client.PostAsJsonAsync($"/api/simulator/stations/{stationA}/heartbeat", body)).StatusCode);
        client.DefaultRequestHeaders.Add("X-Station-Key-Id", keyId);
        client.DefaultRequestHeaders.Add("X-Station-Secret", secret);
        Assert.Equal(HttpStatusCode.Unauthorized,
            (await client.PostAsJsonAsync($"/api/simulator/stations/{stationB}/heartbeat", body)).StatusCode);
        var accepted = await client.PostAsJsonAsync($"/api/simulator/stations/{stationA}/heartbeat", body);
        Assert.Equal(HttpStatusCode.OK, accepted.StatusCode);
        Assert.DoesNotContain(secret, await accepted.Content.ReadAsStringAsync());
        Assert.Equal(HttpStatusCode.BadRequest,
            (await client.PostAsJsonAsync($"/api/simulator/stations/{stationA}/heartbeat",
                new { version = 1, occurredAt = DateTime.UtcNow.AddMinutes(1) })).StatusCode);
        await fixture.InDatabase(async db =>
        {
            var a = await db.Stations.SingleAsync(x => x.StationId == stationA);
            var b = await db.Stations.SingleAsync(x => x.StationId == stationB);
            Assert.Equal(StationConnectionStatus.Online, a.ConnectionStatus);
            Assert.Equal(StationOperationalStatus.Maintenance, a.OperationalStatus);
            Assert.NotNull(a.LastSeenAt);
            Assert.Equal(StationConnectionStatus.Offline, b.ConnectionStatus);
        });

        long commandId = 0;
        await fixture.InDatabase(async db =>
        {
            var command = new StationCommand { StationId = stationA, CommandType = "REQUEST_SNAPSHOT",
                Payload = "{\"version\":1}", Status = StationCommandStatus.Pending, CreatedAt = DateTime.UtcNow };
            db.StationCommands.Add(command);
            await db.SaveChangesAsync(); commandId = command.CommandId;
            db.CommandDeliveries.Add(new CommandDelivery { CommandId = commandId,
                DeadlineAt = DateTime.UtcNow.AddMinutes(2) });
            await db.SaveChangesAsync();
        });
        var firstPoll = await client.GetFromJsonAsync<System.Text.Json.JsonElement>($"/api/simulator/stations/{stationA}/commands");
        Assert.Equal(commandId, firstPoll.GetProperty("data")[0].GetProperty("commandId").GetInt64());
        var secondPoll = await client.GetFromJsonAsync<System.Text.Json.JsonElement>($"/api/simulator/stations/{stationA}/commands");
        Assert.Equal(0, secondPoll.GetProperty("data").GetArrayLength());
        await fixture.InDatabase(async db =>
        {
            var delivery = await db.CommandDeliveries.SingleAsync(x => x.CommandId == commandId);
            delivery.LeaseUntil = DateTime.UtcNow.AddSeconds(-1);
            await db.SaveChangesAsync();
        });
        var replayPoll = await client.GetFromJsonAsync<System.Text.Json.JsonElement>($"/api/simulator/stations/{stationA}/commands");
        Assert.Equal(commandId, replayPoll.GetProperty("data")[0].GetProperty("commandId").GetInt64());
        await fixture.InDatabase(async db =>
        {
            var delivery = await db.CommandDeliveries.SingleAsync(x => x.CommandId == commandId);
            Assert.Equal(2, delivery.AttemptCount);
            Assert.Equal(1, (await db.StationCommands.SingleAsync(x => x.CommandId == commandId)).RetryCount);
        });

        var eventId = Guid.NewGuid().ToString("N");
        var occurredAt = DateTime.UtcNow;
        var eventBody = new { version = 1, eventIdentifier = eventId, eventType = "COMMAND_ACCEPTED",
            occurredAt, commandId, payload = new { version = 1 } };
        var ingested = await client.PostAsJsonAsync($"/api/simulator/stations/{stationA}/events", eventBody);
        Assert.Equal(HttpStatusCode.Accepted, ingested.StatusCode);
        var replayed = await client.PostAsJsonAsync($"/api/simulator/stations/{stationA}/events", eventBody);
        Assert.Equal(HttpStatusCode.Accepted, replayed.StatusCode);
        var replayData = (await replayed.Content.ReadFromJsonAsync<System.Text.Json.JsonElement>()).GetProperty("data");
        Assert.True(replayData[0].GetProperty("replayed").GetBoolean());
        var changed = await client.PostAsJsonAsync($"/api/simulator/stations/{stationA}/events", new
        { version = 1, eventIdentifier = eventId, eventType = "COMMAND_FAILED", occurredAt, commandId, payload = new { version = 1 } });
        Assert.Equal((HttpStatusCode)207, changed.StatusCode);
        Assert.Equal(409, (await changed.Content.ReadFromJsonAsync<System.Text.Json.JsonElement>())
            .GetProperty("data")[0].GetProperty("status").GetInt32());

        var goodId = Guid.NewGuid().ToString("N");
        var batch = await client.PostAsJsonAsync($"/api/simulator/stations/{stationA}/events", new object[]
        {
            new { version = 1, eventIdentifier = goodId, eventType = "HEARTBEAT", occurredAt = DateTime.UtcNow },
            new { version = 1, eventIdentifier = Guid.NewGuid().ToString("N"), eventType = "COMMAND_ACCEPTED",
                occurredAt = DateTime.UtcNow, commandId = long.MaxValue }
        });
        Assert.Equal((HttpStatusCode)207, batch.StatusCode);
        await fixture.InDatabase(async db =>
        {
            Assert.Equal(1, await db.StationEvents.CountAsync(x => x.StationId == stationA && x.EventIdentifier == eventId));
            Assert.Equal(1, await db.StationEvents.CountAsync(x => x.StationId == stationA && x.EventIdentifier == goodId));
        });
    }
}
