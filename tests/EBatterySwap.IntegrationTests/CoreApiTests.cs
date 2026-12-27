using System.Net;
using System.Net.Http.Json;
using System.Net.Http.Headers;
using System.Text.Json;
using EBatterySwap.Domain.Enums;
using Microsoft.EntityFrameworkCore;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace EBatterySwap.IntegrationTests;

public sealed class CoreApiTests(ApiFixture fixture) : IClassFixture<ApiFixture>
{
    private HttpClient Client() => fixture.CreateClient(new() { BaseAddress = new Uri("https://localhost") });
    [Fact]
    public async Task Vehicle_capacity_cannot_drop_below_active_assignments()
    {
        var (customer, userId, _) = await Customer(); using var c = customer;
        long vehicleId = 0;
        await fixture.InDatabase(async db =>
        {
            var vehicle = await db.Vehicles.SingleAsync(x => x.LicensePlate == "29A-12345");
            vehicle.UserId = userId; vehicleId = vehicle.VehicleId;
            await db.SaveChangesAsync();
            Assert.Equal(2, await db.BatteryAssignments.CountAsync(x => x.VehicleId == vehicleId && x.EndedAt == null));
        });
        var request = new { licensePlate = "29A-12345", modelName = "Demo", batteryCapacityCount = 1, status = "Active" };
        Assert.Equal(HttpStatusCode.Conflict, (await c.PutAsJsonAsync($"/api/vehicles/{vehicleId}", request)).StatusCode);
        await fixture.InDatabase(async db =>
        {
            var assignment = await db.BatteryAssignments.FirstAsync(x => x.VehicleId == vehicleId && x.EndedAt == null);
            assignment.EndedAt = DateTime.UtcNow; await db.SaveChangesAsync();
        });
        Assert.Equal(HttpStatusCode.OK, (await c.PutAsJsonAsync($"/api/vehicles/{vehicleId}", request)).StatusCode);
    }

    [Fact]
    public async Task Authentication_datastore_outage_returns_503()
    {
        var (customer, _, _) = await Customer(); using var c = customer;
        using var unavailable = fixture.WithWebHostBuilder(builder => builder.ConfigureTestServices(services =>
            services.AddDbContext<EBatterySwap.Infrastructure.Persistence.ApplicationDbContext>(options =>
                options.UseSqlServer("Server=127.0.0.1,1;Database=missing;User Id=test;Password=unused;TrustServerCertificate=True;Connect Timeout=1;Connect Retry Count=0",
                    sql => sql.EnableRetryOnFailure(0)))));
        using var client = unavailable.CreateClient(new() { BaseAddress = new Uri("https://localhost") });
        client.DefaultRequestHeaders.Authorization = c.DefaultRequestHeaders.Authorization;
        Assert.Equal(HttpStatusCode.ServiceUnavailable, (await client.GetAsync("/api/health/db")).StatusCode);
    }
    [Fact]
    public async Task Inactive_role_invalidates_existing_token()
    {
        var (customer, _, _) = await Customer("STAFF"); using var c = customer;
        try
        {
            await fixture.InDatabase(async db => { var role = await db.Roles.SingleAsync(x => x.RoleCode == "STAFF"); role.IsActive = false; await db.SaveChangesAsync(); });
            Assert.Equal(HttpStatusCode.Unauthorized, (await c.GetAsync("/api/users/me")).StatusCode);
        }
        finally
        {
            await fixture.InDatabase(async db => { var role = await db.Roles.SingleAsync(x => x.RoleCode == "STAFF"); role.IsActive = true; await db.SaveChangesAsync(); });
        }
    }
    [Fact]
    public async Task Unexpected_failure_returns_500_without_stack_or_secret()
    {
        var (customer, _, email) = await Customer(); using var c = customer;
        using var broken = fixture.WithWebHostBuilder(builder => builder.ConfigureTestServices(services =>
            services.AddScoped<EBatterySwap.Application.Interfaces.ITokenService, FailingTokenService>()));
        using var client = broken.CreateClient(new() { BaseAddress = new Uri("https://localhost") });
        var response = await client.PostAsJsonAsync("/api/auth/login", new { email, password = "Customer_pass_123!" });
        Assert.Equal(HttpStatusCode.InternalServerError, response.StatusCode);
        var text = await response.Content.ReadAsStringAsync();
        Assert.DoesNotContain("internal-secret-marker", text);
        Assert.DoesNotContain("StackTrace", text);
        Assert.True(JsonDocument.Parse(text).RootElement.TryGetProperty("traceId", out _));
    }
    private sealed class FailingTokenService : EBatterySwap.Application.Interfaces.ITokenService
    {
        public EBatterySwap.Application.Interfaces.AccessToken Issue(EBatterySwap.Domain.Entities.User user)
            => throw new InvalidOperationException("internal-secret-marker");
    }

    [Fact]
    public async Task Vehicle_update_persists_and_rejects_invalid_capacity_and_owner_injection()
    {
        var (customer, _, _) = await Customer(); using var c = customer;
        var plate = "UP-" + Guid.NewGuid().ToString("N")[..10];
        var response = await c.PostAsJsonAsync("/api/vehicles", new { licensePlate = plate, modelName = "Before", batteryCapacityCount = 1 });
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        var id = (await response.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("data").GetProperty("vehicleId").GetInt64();
        Assert.Equal(HttpStatusCode.OK, (await c.PutAsJsonAsync($"/api/vehicles/{id}", new { licensePlate = plate, modelName = "After", batteryCapacityCount = 2, status = "Inactive" })).StatusCode);
        var updated = (await (await c.GetAsync($"/api/vehicles/{id}")).Content.ReadFromJsonAsync<JsonElement>()).GetProperty("data");
        Assert.Equal("After", updated.GetProperty("modelName").GetString());
        Assert.Equal("Inactive", updated.GetProperty("status").GetString());
        Assert.Equal(HttpStatusCode.BadRequest, (await c.PostAsJsonAsync("/api/vehicles", new { licensePlate = "BAD", modelName = "M", batteryCapacityCount = 3 })).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await c.PostAsJsonAsync("/api/vehicles", new { licensePlate = "BAD", modelName = "M", batteryCapacityCount = 1, userId = 123 })).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await c.GetAsync("/api/vehicles?pageSize=101")).StatusCode);
    }

    [Fact]
    public async Task Legacy_email_case_and_spaces_are_found_without_rewriting_records()
    {
        var (customer, id, email) = await Customer(); using var c = customer;
        await fixture.InDatabase(async db => { var user = await db.Users.FindAsync(id); user!.Email = "  " + email.ToLowerInvariant() + "  "; await db.SaveChangesAsync(); });
        using var login = Client();
        Assert.Equal(HttpStatusCode.OK, (await login.PostAsJsonAsync("/api/auth/login", new { email = email.ToUpperInvariant(), password = "Customer_pass_123!" })).StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, (await login.PostAsJsonAsync("/api/auth/register", new { email, password = "Other-password-123", fullName = "Duplicate" })).StatusCode);
    }
    [Fact]
    public async Task OpenApi_describes_bearer_and_public_auth_endpoints()
    {
        var (customer, _, _) = await Customer(); using var c = customer;
        using var development = fixture.WithWebHostBuilder(builder => builder.UseSetting("environment", "Development"));
        using var client = development.CreateClient(new() { BaseAddress = new Uri("https://localhost") });
        client.DefaultRequestHeaders.Authorization = c.DefaultRequestHeaders.Authorization;
        var response = await client.GetAsync("/openapi/v1.json");
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var document = await response.Content.ReadFromJsonAsync<JsonElement>();
        Assert.True(document.GetProperty("components").TryGetProperty("securitySchemes", out var schemes));
        Assert.Equal("bearer", schemes.GetProperty("Bearer").GetProperty("scheme").GetString());
        var paths = document.GetProperty("paths");
        Assert.True(paths.GetProperty("/api/vehicles").GetProperty("get").TryGetProperty("security", out _));
        Assert.False(paths.GetProperty("/api/auth/register").GetProperty("post").TryGetProperty("security", out _));
    }
    [Fact]
    public async Task Missing_status_does_not_silently_change_account_to_pending()
    {
        var (admin, _, _) = await Customer("ADMIN");
        var (customer, id, _) = await Customer();
        using var a = admin; using var c = customer;
        Assert.Equal(HttpStatusCode.BadRequest, (await a.PatchAsJsonAsync($"/api/users/{id}/status", new { })).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await c.GetAsync("/api/users/me")).StatusCode);
    }

    [Fact]
    public async Task Login_rate_limit_returns_problem_details()
    {
        using var limited = fixture.WithWebHostBuilder(builder => builder.ConfigureAppConfiguration((_, config) =>
            Microsoft.Extensions.Configuration.MemoryConfigurationBuilderExtensions.AddInMemoryCollection(config,
                new Dictionary<string, string?> { ["AuthRateLimit:PermitLimit"] = "2" })));
        using var client = limited.CreateClient(new() { BaseAddress = new Uri("https://localhost") });
        for (var i = 0; i < 2; i++)
            Assert.Equal(HttpStatusCode.Unauthorized, (await client.PostAsJsonAsync("/api/auth/login", new { email = "missing@example.test", password = "Unknown-password" })).StatusCode);
        var rejected = await client.PostAsJsonAsync("/api/auth/login", new { email = "missing@example.test", password = "Unknown-password" });
        Assert.Equal(HttpStatusCode.TooManyRequests, rejected.StatusCode);
        Assert.True((await rejected.Content.ReadFromJsonAsync<JsonElement>()).TryGetProperty("traceId", out _));
    }

    [Fact]
    public async Task Expired_token_is_rejected()
    {
        var (client, id, _) = await Customer(); using var c = client;
        var token = new System.IdentityModel.Tokens.Jwt.JwtSecurityToken("EBatterySwap.Tests", "EBatterySwap.Tests",
            [new System.Security.Claims.Claim("sub", id.ToString()), new System.Security.Claims.Claim("role", "CUSTOMER")],
            DateTime.UtcNow.AddMinutes(-10), DateTime.UtcNow.AddMinutes(-5),
            new Microsoft.IdentityModel.Tokens.SigningCredentials(new Microsoft.IdentityModel.Tokens.SymmetricSecurityKey(System.Text.Encoding.UTF8.GetBytes(ApiFixture.SigningKey)), Microsoft.IdentityModel.Tokens.SecurityAlgorithms.HmacSha256));
        c.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", new System.IdentityModel.Tokens.Jwt.JwtSecurityTokenHandler().WriteToken(token));
        Assert.Equal(HttpStatusCode.Unauthorized, (await c.GetAsync("/api/users/me")).StatusCode);
    }
    private async Task<(HttpClient Client, long Id, string Email)> Customer(string role = "CUSTOMER")
    {
        var client = Client();
        var email = $"{Guid.NewGuid():N}@example.test";
        var register = await client.PostAsJsonAsync("/api/auth/register", new { email, password = "Customer_pass_123!", fullName = "Customer" });
        Assert.Equal(HttpStatusCode.Created, register.StatusCode);
        var body = await register.Content.ReadFromJsonAsync<JsonElement>();
        var id = body.GetProperty("data").GetProperty("userId").GetInt64();
        if (role != "CUSTOMER") await fixture.InDatabase(async db =>
        {
            var user = await db.Users.SingleAsync(x => x.UserId == id);
            user.RoleId = await db.Roles.Where(x => x.RoleCode == role).Select(x => x.RoleId).SingleAsync();
            await db.SaveChangesAsync();
        });
        var login = await client.PostAsJsonAsync("/api/auth/login", new { email, password = "Customer_pass_123!" });
        Assert.Equal(HttpStatusCode.OK, login.StatusCode);
        var token = (await login.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("data").GetProperty("accessToken").GetString();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);
        return (client, id, email);
    }

    [Fact]
    public async Task Full_customer_flow_preserves_ownership_and_profile_fields()
    {
        var (client, id, _) = await Customer();
        using var owner = client;
        Assert.Equal(HttpStatusCode.OK, (await owner.GetAsync("/api/auth/me")).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await owner.PutAsJsonAsync("/api/users/me", new { fullName = "Updated", phoneNumber = "0901234567" })).StatusCode);
        var created = await owner.PostAsJsonAsync("/api/vehicles", new { licensePlate = "TEST-" + Guid.NewGuid().ToString("N")[..10], modelName = "Model", batteryCapacityCount = 2 });
        Assert.Equal(HttpStatusCode.Created, created.StatusCode);
        var vehicle = (await created.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("data");
        var vehicleId = vehicle.GetProperty("vehicleId").GetInt64();
        Assert.Equal(id, vehicle.GetProperty("userId").GetInt64());
        Assert.Equal(HttpStatusCode.OK, (await owner.GetAsync($"/api/vehicles/{vehicleId}")).StatusCode);
        var (stranger, _, _) = await Customer();
        using var other = stranger;
        Assert.Equal(HttpStatusCode.NotFound, (await other.GetAsync($"/api/vehicles/{vehicleId}")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await other.PutAsJsonAsync($"/api/vehicles/{vehicleId}", new { licensePlate = "OTHER", modelName = "Other", batteryCapacityCount = 1, status = "Inactive" })).StatusCode);
        var list = (await (await other.GetAsync("/api/vehicles")).Content.ReadFromJsonAsync<JsonElement>()).GetProperty("data");
        Assert.Equal(0, list.GetProperty("totalCount").GetInt32());
    }

    [Fact]
    public async Task Register_does_not_accept_role_or_status_from_client()
    {
        using var client = Client();
        var response = await client.PostAsJsonAsync("/api/auth/register", new { email = $"{Guid.NewGuid():N}@example.test", password = "Customer_pass_123!", fullName = "Customer", roleId = 2, status = "Disabled" });
        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    [Fact]
    public async Task Locked_customer_and_changed_role_invalidate_existing_token()
    {
        var (client, id, email) = await Customer();
        using var customer = client;
        await fixture.InDatabase(async db => { var user = await db.Users.FindAsync(id); user!.Status = UserStatus.Locked; await db.SaveChangesAsync(); });
        Assert.Equal(HttpStatusCode.Unauthorized, (await customer.GetAsync("/api/users/me")).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await customer.PostAsJsonAsync("/api/auth/login", new { email, password = "Customer_pass_123!" })).StatusCode);
        var (admin, adminId, _) = await Customer("ADMIN");
        using var privileged = admin;
        await fixture.InDatabase(async db => { var user = await db.Users.FindAsync(adminId); user!.RoleId = await db.Roles.Where(x => x.RoleCode == "CUSTOMER").Select(x => x.RoleId).SingleAsync(); await db.SaveChangesAsync(); });
        Assert.Equal(HttpStatusCode.Unauthorized, (await privileged.GetAsync("/api/users")).StatusCode);
    }

    [Theory]
    [InlineData("CUSTOMER", HttpStatusCode.Forbidden)]
    [InlineData("STAFF", HttpStatusCode.Forbidden)]
    [InlineData("ADMIN", HttpStatusCode.OK)]
    public async Task Only_admin_can_list_users(string role, HttpStatusCode expected)
    {
        var (client, _, _) = await Customer(role);
        using var actor = client;
        Assert.Equal(expected, (await actor.GetAsync("/api/users")).StatusCode);
    }

    [Fact]
    public async Task Admin_can_lock_customer_and_staff_but_not_admin()
    {
        var (admin, adminId, _) = await Customer("ADMIN");
        var (customer, customerId, _) = await Customer();
        var (staff, staffId, _) = await Customer("STAFF");
        using var a = admin; using var c = customer; using var s = staff;
        Assert.Equal(HttpStatusCode.OK, (await a.PatchAsJsonAsync($"/api/users/{customerId}/status", new { status = "Locked" })).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await c.GetAsync("/api/users/me")).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await a.PatchAsJsonAsync($"/api/users/{staffId}/status", new { status = "Disabled" })).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await s.GetAsync("/api/users/me")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await a.PatchAsJsonAsync($"/api/users/{adminId}/status", new { status = "Locked" })).StatusCode);
    }

    [Fact]
    public async Task Concurrent_duplicate_email_returns_one_conflict()
    {
        using var client = Client();
        var email = $"{Guid.NewGuid():N}@example.test";
        var request = new { email, password = "Customer_pass_123!", fullName = "Race" };
        var results = await Task.WhenAll(client.PostAsJsonAsync("/api/auth/register", request), client.PostAsJsonAsync("/api/auth/register", request));
        Assert.Single(results, x => x.StatusCode == HttpStatusCode.Created);
        Assert.Single(results, x => x.StatusCode == HttpStatusCode.Conflict);
    }

    [Fact]
    public async Task Concurrent_duplicate_plate_returns_one_conflict()
    {
        var (client, _, _) = await Customer(); using var c = client;
        var request = new { licensePlate = "RACE-" + Guid.NewGuid().ToString("N")[..10], modelName = "M", batteryCapacityCount = 1 };
        var results = await Task.WhenAll(c.PostAsJsonAsync("/api/vehicles", request), c.PostAsJsonAsync("/api/vehicles", request));
        Assert.Single(results, x => x.StatusCode == HttpStatusCode.Created);
        Assert.Single(results, x => x.StatusCode == HttpStatusCode.Conflict);
    }

    [Fact]
    public async Task Invalid_input_and_json_return_problem_details_without_internal_details()
    {
        using var client = Client();
        var invalid = await client.PostAsJsonAsync("/api/auth/register", new { email = "invalid", password = "short", fullName = "" });
        Assert.Equal(HttpStatusCode.BadRequest, invalid.StatusCode);
        var body = await invalid.Content.ReadFromJsonAsync<JsonElement>();
        Assert.True(body.TryGetProperty("errors", out _));
        Assert.True(body.TryGetProperty("traceId", out _));
        var malformed = await client.PostAsync("/api/auth/register", new StringContent("{bad", System.Text.Encoding.UTF8, "application/json"));
        Assert.Equal(HttpStatusCode.BadRequest, malformed.StatusCode);
        Assert.DoesNotContain("System.", await malformed.Content.ReadAsStringAsync());
    }

    [Fact]
    public async Task Missing_and_forged_tokens_return_401()
    {
        using var client = Client();
        Assert.Equal(HttpStatusCode.Unauthorized, (await client.GetAsync("/api/users/me")).StatusCode);
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", "invalid.token.value");
        Assert.Equal(HttpStatusCode.Unauthorized, (await client.GetAsync("/api/users/me")).StatusCode);
    }

    [Fact]
    public async Task All_entity_mappings_query_real_sql_schema()
    {
        await fixture.InDatabase(async db =>
        {
            Assert.Equal(23, db.Model.GetEntityTypes().Count());
            foreach (var entity in db.Model.GetEntityTypes())
            {
                var method = typeof(CoreApiTests).GetMethod(nameof(QueryEntity), System.Reflection.BindingFlags.Static | System.Reflection.BindingFlags.NonPublic)!.MakeGenericMethod(entity.ClrType);
                await (Task)method.Invoke(null, [db])!;
            }
        });
    }
    private static async Task QueryEntity<T>(EBatterySwap.Infrastructure.Persistence.ApplicationDbContext db) where T : class
        => await db.Set<T>().AsNoTracking().Take(1).ToListAsync();

    [Fact]
    public async Task Register_creates_customer_and_returns_safe_profile()
    {
        using var client = fixture.CreateClient(new() { BaseAddress = new Uri("https://localhost") });
        var response = await client.PostAsJsonAsync("/api/auth/register", new
        {
            email = $"{Guid.NewGuid():N}@example.test", password = "Customer_pass_123!", fullName = "Customer"
        });
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        Assert.DoesNotContain("password", await response.Content.ReadAsStringAsync(), StringComparison.OrdinalIgnoreCase);
    }
}
