using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace EBatterySwap.IntegrationTests;

public sealed class Stage4HandoverTests(ApiFixture fixture) : IClassFixture<ApiFixture>
{
    private static async Task<long> Register(HttpClient client, string email)
    {
        var response = await client.PostAsJsonAsync("/api/auth/register", new { email, password = "Password_123456!", fullName = "Tester" });
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        return (await response.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("data").GetProperty("userId").GetInt64();
    }
    private static async Task Login(HttpClient client, string email)
    {
        var response = await client.PostAsJsonAsync("/api/auth/login", new { email, password = "Password_123456!" });
        var token = (await response.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("data").GetProperty("accessToken").GetString();
        client.DefaultRequestHeaders.Authorization = new System.Net.Http.Headers.AuthenticationHeaderValue("Bearer", token);
    }
    [Fact]
    public async Task Handover_is_atomic_idempotent_and_respects_capacity()
    {
        using var customer = fixture.CreateClient(new() { BaseAddress = new Uri("https://localhost") });
        using var admin = fixture.CreateClient(new() { BaseAddress = new Uri("https://localhost") });
        var customerEmail = $"{Guid.NewGuid():N}@example.test";
        var adminEmail = $"{Guid.NewGuid():N}@example.test";
        await Register(customer, customerEmail);
        var adminId = await Register(admin, adminEmail);
        await fixture.InDatabase(async db =>
        {
            var user = await db.Users.FindAsync(adminId);
            user!.RoleId = await db.Roles.Where(x => x.RoleCode == "ADMIN").Select(x => x.RoleId).SingleAsync();
            await db.SaveChangesAsync();
        });
        await Login(customer, customerEmail); await Login(admin, adminEmail);
        var plate = "H" + Guid.NewGuid().ToString("N")[..10];
        var vehicleResponse = await customer.PostAsJsonAsync("/api/vehicles", new { licensePlate = plate, modelName = "Two cell", batteryCapacityCount = 2 });
        var vehicleId = (await vehicleResponse.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("data").GetProperty("vehicleId").GetInt64();
        var serial1 = "H" + Guid.NewGuid().ToString("N")[..12];
        var serial2 = "H" + Guid.NewGuid().ToString("N")[..12];
        var battery1 = (await (await admin.PostAsJsonAsync("/api/batteries", new { serialNumber = serial1 })).Content.ReadFromJsonAsync<JsonElement>())
            .GetProperty("data").GetProperty("batteryId").GetInt64();
        var battery2 = (await (await admin.PostAsJsonAsync("/api/batteries", new { serialNumber = serial2 })).Content.ReadFromJsonAsync<JsonElement>())
            .GetProperty("data").GetProperty("batteryId").GetInt64();
        async Task<HttpResponseMessage> Handover(string key, long[] batteryIds)
        {
            using var message = new HttpRequestMessage(HttpMethod.Post, "/api/handovers")
            { Content = JsonContent.Create(new { vehicleId, batteryIds }) };
            message.Headers.Add("Idempotency-Key", key);
            return await admin.SendAsync(message);
        }
        var key = Guid.NewGuid().ToString("N");
        var created = await Handover(key, [battery1, battery2]);
        Assert.Equal(HttpStatusCode.Created, created.StatusCode);
        var first = (await created.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("data");
        Assert.Equal(2, first.GetProperty("assignments").GetArrayLength());
        var retry = await Handover(key, [battery2, battery1]);
        Assert.Equal(HttpStatusCode.Created, retry.StatusCode);
        var replay = (await retry.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("data");
        Assert.Equal(first.GetProperty("assignments")[0].GetProperty("assignmentId").GetInt64(),
            replay.GetProperty("assignments")[0].GetProperty("assignmentId").GetInt64());
        Assert.Equal(HttpStatusCode.Conflict, (await Handover(key, [battery1])).StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, (await Handover(Guid.NewGuid().ToString("N"), [battery1])).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await customer.GetAsync($"/api/vehicles/{vehicleId}/assignments")).StatusCode);
        await fixture.InDatabase(async db =>
        {
            Assert.Equal(2, await db.BatteryAssignments.CountAsync(x => x.VehicleId == vehicleId && x.EndedAt == null));
            Assert.Equal(2, await db.Batteries.CountAsync(x => (x.BatteryId == battery1 || x.BatteryId == battery2) &&
                x.LocationType == EBatterySwap.Domain.Enums.BatteryLocationType.Vehicle));
            Assert.Equal(1, await db.ApiRequestRecords.CountAsync(x => x.ActorScope == $"USER:{adminId}" && x.IdempotencyKey == key));
        });
        var reclaimedAssignmentId = first.GetProperty("assignments")[0].GetProperty("assignmentId").GetInt64();
        Assert.Equal(HttpStatusCode.OK, (await admin.PostAsJsonAsync(
            $"/api/operations/assignments/{reclaimedAssignmentId}/return-to-storage",
            new { reason = "Physical return confirmed by staff" })).StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, (await admin.PostAsJsonAsync(
            $"/api/operations/assignments/{reclaimedAssignmentId}/return-to-storage",
            new { reason = "Duplicate" })).StatusCode);
        await fixture.InDatabase(async db =>
        {
            var assignment = await db.BatteryAssignments.SingleAsync(x => x.AssignmentId == reclaimedAssignmentId);
            Assert.NotNull(assignment.EndedAt);
            Assert.Equal(EBatterySwap.Domain.Enums.BatteryLocationType.Storage,
                (await db.Batteries.SingleAsync(x => x.BatteryId == assignment.BatteryId)).LocationType);
        });

        var secondVehicle = await customer.PostAsJsonAsync("/api/vehicles", new
        { licensePlate = "H" + Guid.NewGuid().ToString("N")[..10], modelName = "One cell", batteryCapacityCount = 1 });
        var secondVehicleId = (await secondVehicle.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("data").GetProperty("vehicleId").GetInt64();
        var third = (await (await admin.PostAsJsonAsync("/api/batteries", new
        { serialNumber = "H" + Guid.NewGuid().ToString("N")[..12] })).Content.ReadFromJsonAsync<JsonElement>())
            .GetProperty("data").GetProperty("batteryId").GetInt64();
        var fourth = (await (await admin.PostAsJsonAsync("/api/batteries", new
        { serialNumber = "H" + Guid.NewGuid().ToString("N")[..12] })).Content.ReadFromJsonAsync<JsonElement>())
            .GetProperty("data").GetProperty("batteryId").GetInt64();
        async Task<HttpResponseMessage> CompetingHandover(long batteryId)
        {
            using var message = new HttpRequestMessage(HttpMethod.Post, "/api/handovers")
            { Content = JsonContent.Create(new { vehicleId = secondVehicleId, batteryIds = new[] { batteryId } }) };
            message.Headers.Add("Idempotency-Key", Guid.NewGuid().ToString("N"));
            return await admin.SendAsync(message);
        }
        var competing = await Task.WhenAll(CompetingHandover(third), CompetingHandover(fourth));
        Assert.Single(competing, x => x.StatusCode == HttpStatusCode.Created);
        Assert.Single(competing, x => x.StatusCode == HttpStatusCode.Conflict);
        await fixture.InDatabase(async db => Assert.Equal(1,
            await db.BatteryAssignments.CountAsync(x => x.VehicleId == secondVehicleId && x.EndedAt == null)));

        // The first vehicle now has one assigned battery and capacity two.
        // A concurrent capacity reduction and second handover must serialize.
        var reclaimedBatteryId = first.GetProperty("assignments")[0].GetProperty("batteryId").GetInt64();
        var race = await Task.WhenAll(
            Handover(Guid.NewGuid().ToString("N"), [reclaimedBatteryId]),
            customer.PutAsJsonAsync($"/api/vehicles/{vehicleId}", new
            { licensePlate = plate, modelName = "Two cell", batteryCapacityCount = 1, status = "Active" }));
        Assert.True((race[0].StatusCode == HttpStatusCode.Created && race[1].StatusCode == HttpStatusCode.Conflict)
            || (race[0].StatusCode == HttpStatusCode.Conflict && race[1].StatusCode == HttpStatusCode.OK));
        await fixture.InDatabase(async db =>
        {
            var capacity = (await db.Vehicles.FindAsync(vehicleId))!.BatteryCapacityCount;
            Assert.Equal((int)capacity, await db.BatteryAssignments.CountAsync(x => x.VehicleId == vehicleId && x.EndedAt == null));
        });
        Assert.Equal(HttpStatusCode.OK, (await customer.PutAsJsonAsync($"/api/vehicles/{vehicleId}", new
        { licensePlate = plate, modelName = "Two cell", batteryCapacityCount = 2, status = "Inactive" })).StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, (await Handover(Guid.NewGuid().ToString("N"), [reclaimedBatteryId])).StatusCode);
    }
}
