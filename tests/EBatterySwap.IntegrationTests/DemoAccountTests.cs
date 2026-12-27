using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using EBatterySwap.Domain.Enums;
using EBatterySwap.Infrastructure.Persistence;
using EBatterySwap.Infrastructure.Security;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace EBatterySwap.IntegrationTests;

public sealed class DemoAccountTests(ApiFixture fixture) : IClassFixture<ApiFixture>
{
    [Fact]
    public async Task Demo_accounts_login_with_eight_characters_and_restarts_preserve_changes()
    {
        using var client = fixture.CreateClient(new() { BaseAddress = new Uri("https://localhost") });
        Assert.Equal(HttpStatusCode.BadRequest, (await client.PostAsJsonAsync("/api/auth/register",
            new { email = "short@demo.test", password = "1234567", fullName = "Short" })).StatusCode);
        // The normal Production host must not provision known demo credentials.
        await fixture.InDatabase(async db => Assert.False(await db.Users.AnyAsync(x => x.Email == "admin@demo.com")));
        await fixture.InDatabase(db => new DemoAccountSeeder(db, new PasswordService(), new UnitOfWork(db)).EnsureCreatedAsync(default));
        foreach (var (email, role) in new[] { ("admin@demo.com", "ADMIN"), ("user@demo.com", "CUSTOMER") })
        {
            var response = await client.PostAsJsonAsync("/api/auth/login", new { email, password = "12345678" });
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            var data = (await response.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("data");
            client.DefaultRequestHeaders.Authorization = new("Bearer", data.GetProperty("accessToken").GetString());
            var me = (await client.GetFromJsonAsync<JsonElement>("/api/auth/me")).GetProperty("data");
            Assert.Equal(role, me.GetProperty("role").GetString());
        }
        string? changedHash = null;
        await fixture.InDatabase(async db =>
        {
            var admin = await db.Users.SingleAsync(x => x.Email == "admin@demo.com");
            changedHash = admin.PasswordHash = new PasswordService().Hash("changed8");
            admin.Status = UserStatus.Locked;
            // Never promote an existing account even if its email matches the demo admin.
            admin.RoleId = await db.Roles.Where(x => x.RoleCode == "CUSTOMER").Select(x => x.RoleId).SingleAsync();
            await db.SaveChangesAsync();
        });
        await fixture.InDatabase(db => new DemoAccountSeeder(db, new PasswordService(), new UnitOfWork(db)).EnsureCreatedAsync(default));
        await fixture.InDatabase(async db =>
        {
            Assert.Equal(2, await db.Users.CountAsync(x => x.Email == "admin@demo.com" || x.Email == "user@demo.com"));
            var admin = await db.Users.Include(x => x.Role).SingleAsync(x => x.Email == "admin@demo.com");
            Assert.Equal(changedHash, admin.PasswordHash);
            Assert.Equal(UserStatus.Locked, admin.Status);
            Assert.Equal("CUSTOMER", admin.Role.RoleCode);
        });
    }
}
