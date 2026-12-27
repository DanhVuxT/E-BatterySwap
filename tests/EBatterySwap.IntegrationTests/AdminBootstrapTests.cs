using System.Diagnostics;
using EBatterySwap.Infrastructure.Security;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace EBatterySwap.IntegrationTests;

public sealed class AdminBootstrapTests(ApiFixture fixture) : IClassFixture<ApiFixture>
{
    [Fact]
    public async Task Concurrent_placeholder_bootstrap_allows_only_one_password_writer()
    {
        var email = $"race-{Guid.NewGuid():N}@example.test";
        await fixture.InDatabase(async db =>
        {
            db.Users.Add(new EBatterySwap.Domain.Entities.User
            {
                Email = email, FullName = "Race", PasswordHash = "REPLACE_WITH_VALID_PASSWORD_HASH",
                RoleId = await db.Roles.Where(x => x.RoleCode == "ADMIN").Select(x => x.RoleId).SingleAsync(),
                CreatedAt = DateTime.UtcNow, Status = EBatterySwap.Domain.Enums.UserStatus.Active
            });
            await db.SaveChangesAsync();
        });
        // Hold row updates until both CLI processes have had time to read the placeholder.
        await using var blocker = new Microsoft.Data.SqlClient.SqlConnection(fixture.Connection);
        await blocker.OpenAsync();
        await using var transaction = (Microsoft.Data.SqlClient.SqlTransaction)await blocker.BeginTransactionAsync();
        var hold = new Microsoft.Data.SqlClient.SqlCommand("SELECT UserId FROM dbo.Users WITH (UPDLOCK, HOLDLOCK) WHERE Email = @email", blocker, transaction);
        hold.Parameters.AddWithValue("@email", email);
        await hold.ExecuteScalarAsync();
        var first = RunBootstrap(email, "First-bootstrap-password!");
        var second = RunBootstrap(email, "Second-bootstrap-password!");
        await Task.Delay(3000);
        await transaction.CommitAsync();
        var results = await Task.WhenAll(first, second);
        Assert.Single(results, x => x == 0);
        Assert.Single(results, x => x != 0);
    }
    [Fact]
    public async Task Bootstrap_replaces_seeded_admin_placeholder_but_not_customer_account()
    {
        Assert.Equal(0, await RunBootstrap("admin@ebatteryswap.local", "Bootstrap-password-123!"));
        await fixture.InDatabase(async db =>
        {
            var user = await db.Users.SingleAsync(x => x.Email == "admin@ebatteryswap.local");
            Assert.True(new PasswordService().Verify(user.PasswordHash, "Bootstrap-password-123!"));
        });
        string customerEmail = "";
        await fixture.InDatabase(async db => customerEmail = await db.Users.Where(x => x.Role.RoleCode == "CUSTOMER").Select(x => x.Email).FirstAsync());
        Assert.NotEqual(0, await RunBootstrap(customerEmail, "Bootstrap-password-123!"));
    }

    [Fact]
    public async Task Bootstrap_creates_hashed_admin_and_refuses_to_overwrite_credentials()
    {
        var email = $"bootstrap-{Guid.NewGuid():N}@example.test";
        Assert.Equal(0, await RunBootstrap(email, "Bootstrap-password-123!"));
        await fixture.InDatabase(async db =>
        {
            var user = await db.Users.Include(x => x.Role).SingleAsync(x => x.Email == email.ToUpperInvariant());
            Assert.Equal("ADMIN", user.Role.RoleCode);
            Assert.True(new PasswordService().Verify(user.PasswordHash, "Bootstrap-password-123!"));
        });
        Assert.NotEqual(0, await RunBootstrap(email, "Another-password-123!"));
        await fixture.InDatabase(async db =>
        {
            var user = await db.Users.SingleAsync(x => x.Email == email.ToUpperInvariant());
            Assert.True(new PasswordService().Verify(user.PasswordHash, "Bootstrap-password-123!"));
        });
    }

    private async Task<int> RunBootstrap(string email, string password)
    {
        var start = new ProcessStartInfo("dotnet") { RedirectStandardOutput = true, RedirectStandardError = true };
        start.ArgumentList.Add(typeof(Program).Assembly.Location);
        start.ArgumentList.Add("--bootstrap-admin");
        start.Environment["ConnectionStrings__DefaultConnection"] = fixture.Connection;
        start.Environment["Jwt__SigningKey"] = ApiFixture.SigningKey;
        start.Environment["BootstrapAdmin__Email"] = email;
        start.Environment["BootstrapAdmin__Password"] = password;
        start.Environment["ASPNETCORE_URLS"] = "http://127.0.0.1:0";
        using var process = Process.Start(start)!;
        var stdout = process.StandardOutput.ReadToEndAsync();
        var stderr = process.StandardError.ReadToEndAsync();
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(15));
        try { await process.WaitForExitAsync(timeout.Token); }
        catch (OperationCanceledException)
        {
            process.Kill(entireProcessTree: true);
            await process.WaitForExitAsync();
            throw new Xunit.Sdk.XunitException("Bootstrap command must exit instead of starting the HTTP server.");
        }
        Assert.DoesNotContain(password, await stdout + await stderr);
        return process.ExitCode;
    }
}
