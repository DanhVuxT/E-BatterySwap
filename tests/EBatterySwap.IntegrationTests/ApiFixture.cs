using EBatterySwap.Infrastructure.Persistence;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Data.SqlClient;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace EBatterySwap.IntegrationTests;

public sealed class ApiFixture : WebApplicationFactory<Program>, IAsyncLifetime
{
    private readonly string databaseName = "EBatterySwap_Test_" + Guid.NewGuid().ToString("N");
    public const string SigningKey = "test-only-signing-key-with-at-least-32-bytes-3948";
    private string MasterConnection => Environment.GetEnvironmentVariable("TestSqlConnection")
        ?? throw new InvalidOperationException("Set TestSqlConnection to a disposable SQL Server. See docker-compose.tests.yml.");
    public string Connection => new SqlConnectionStringBuilder(MasterConnection) { InitialCatalog = databaseName }.ConnectionString;

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.UseEnvironment("Production");
        builder.UseSetting("ConnectionStrings:DefaultConnection", Connection);
        builder.UseSetting("Jwt:SigningKey", SigningKey);
        builder.UseSetting("Jwt:Issuer", "EBatterySwap.Tests");
        builder.UseSetting("Jwt:Audience", "EBatterySwap.Tests");
        builder.ConfigureAppConfiguration((_, config) => config.AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["ConnectionStrings:DefaultConnection"] = Connection,
            ["Jwt:SigningKey"] = SigningKey,
            ["Jwt:Issuer"] = "EBatterySwap.Tests",
            ["Jwt:Audience"] = "EBatterySwap.Tests",
            ["AuthRateLimit:PermitLimit"] = "1000"
            ,["Mail:Host"] = Environment.GetEnvironmentVariable("TestMailHost") ?? "localhost"
        }));
    }

    public async Task InitializeAsync()
    {
        await using var master = new SqlConnection(MasterConnection);
        await master.OpenAsync();
        await new SqlCommand($"CREATE DATABASE [{databaseName}]", master).ExecuteNonQueryAsync();
        await using var connection = new SqlConnection(Connection);
        await connection.OpenAsync();
        // sqlcmd defaults differ from SqlClient: scripts must set their own indexed-column options.
        await new SqlCommand("SET QUOTED_IDENTIFIER OFF;", connection).ExecuteNonQueryAsync();
        await new SqlCommand(await File.ReadAllTextAsync(Path.Combine(AppContext.BaseDirectory, "schema.sql")), connection)
            { CommandTimeout = 120 }.ExecuteNonQueryAsync();
        var seed = (await File.ReadAllTextAsync(Path.Combine(AppContext.BaseDirectory, "seed-data.sql")))
            .Replace("USE E_BatterySwap;", $"USE [{databaseName}];", StringComparison.Ordinal);
        foreach (var batch in System.Text.RegularExpressions.Regex.Split(seed, @"^\s*GO\s*$", System.Text.RegularExpressions.RegexOptions.Multiline))
            if (!string.IsNullOrWhiteSpace(batch)) await new SqlCommand(batch, connection) { CommandTimeout = 120 }.ExecuteNonQueryAsync();
        await new SqlCommand(await File.ReadAllTextAsync(Path.Combine(AppContext.BaseDirectory, "001-stage4-foundation.sql")), connection)
            { CommandTimeout = 120 }.ExecuteNonQueryAsync();
        await new SqlCommand(await File.ReadAllTextAsync(Path.Combine(AppContext.BaseDirectory, "002-stage6-account-security.sql")), connection)
            { CommandTimeout = 120 }.ExecuteNonQueryAsync();
    }

    public async Task InDatabase(Func<ApplicationDbContext, Task> action)
    {
        using var scope = Services.CreateScope();
        await action(scope.ServiceProvider.GetRequiredService<ApplicationDbContext>());
    }

    async Task IAsyncLifetime.DisposeAsync()
    {
        await base.DisposeAsync();
        SqlConnection.ClearAllPools();
        await using var master = new SqlConnection(MasterConnection);
        await master.OpenAsync();
        await new SqlCommand($"ALTER DATABASE [{databaseName}] SET SINGLE_USER WITH ROLLBACK IMMEDIATE; DROP DATABASE [{databaseName}]", master).ExecuteNonQueryAsync();
    }
}
