using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace EBatterySwap.IntegrationTests;
public sealed class CustomerContactTests(ApiFixture fixture) : IClassFixture<ApiFixture>
{
    [Fact]
    public async Task Staff_lookup_is_customer_only_minimal_and_paged_without_admin_access()
    {
        using var client = fixture.CreateClient(new() { BaseAddress = new Uri("https://localhost") });
        var tag = "contact-" + Guid.NewGuid().ToString("N")[..10]; long actorId = 0;
        for (var i = 0; i < 3; i++)
        {
            var r = await client.PostAsJsonAsync("/api/auth/register", new { email = tag + i + "@test.local", password = "12345678", fullName = tag + i });
            Assert.Equal(HttpStatusCode.Created, r.StatusCode);
            if (i == 0) actorId = (await r.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("data").GetProperty("userId").GetInt64();
        }
        async Task Login()
        {
            var r = await client.PostAsJsonAsync("/api/auth/login", new { email = tag + "0@test.local", password = "12345678" });
            client.DefaultRequestHeaders.Authorization = new("Bearer", (await r.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("data").GetProperty("accessToken").GetString());
        }
        await Login(); Assert.Equal(HttpStatusCode.Forbidden, (await client.GetAsync("/api/operations/customers")).StatusCode);
        await fixture.InDatabase(async db => { (await db.Users.FindAsync(actorId))!.RoleId = await db.Roles.Where(x => x.RoleCode == "STAFF").Select(x => x.RoleId).SingleAsync(); await db.SaveChangesAsync(); });
        await Login(); Assert.Equal(HttpStatusCode.Forbidden, (await client.GetAsync("/api/users")).StatusCode);
        long firstId = 0;
        foreach (var page in new[] { 1, 2 })
        {
            var r = await client.GetAsync($"/api/operations/customers?search={tag}&pageSize=1&page={page}");
            Assert.Equal(HttpStatusCode.OK, r.StatusCode); var data = (await r.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("data");
            Assert.Equal(2, data.GetProperty("totalCount").GetInt32()); var contact = data.GetProperty("items")[0];
            Assert.Equal(new[] { "email", "fullName", "phoneNumber", "userId" }, contact.EnumerateObject().Select(x => x.Name).OrderBy(x => x).ToArray());
            var id = contact.GetProperty("userId").GetInt64(); Assert.NotEqual(actorId, id);
            if (page == 1) firstId = id; else Assert.NotEqual(firstId, id);
        }
    }
}
