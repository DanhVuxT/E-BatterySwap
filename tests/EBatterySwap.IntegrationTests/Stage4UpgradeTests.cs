using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace EBatterySwap.IntegrationTests;

public sealed class Stage4UpgradeTests(ApiFixture fixture) : IClassFixture<ApiFixture>
{
    [Fact]
    public async Task Upgrade_is_replayable_and_preserves_stage3_data()
    {
        await using var connection = new SqlConnection(fixture.Connection);
        await connection.OpenAsync();

        async Task<int> CountAsync(string table)
        {
            await using var command = new SqlCommand($"SELECT COUNT(*) FROM dbo.[{table}]", connection);
            return Convert.ToInt32(await command.ExecuteScalarAsync());
        }

        var roleCount = await CountAsync("Role");
        var userCount = await CountAsync("Users");
        var batteryCount = await CountAsync("Battery");
        var versionCount = await CountAsync("SchemaVersion");
        var script = await File.ReadAllTextAsync(Path.Combine(AppContext.BaseDirectory, "001-stage4-foundation.sql"));
        await using (var command = new SqlCommand(script, connection) { CommandTimeout = 120 })
            await command.ExecuteNonQueryAsync();

        Assert.Equal(versionCount, await CountAsync("SchemaVersion"));
        await using (var version = new SqlCommand("SELECT COUNT(*) FROM dbo.SchemaVersion WHERE VersionNumber=1", connection))
            Assert.Equal(1, Convert.ToInt32(await version.ExecuteScalarAsync()));
        Assert.Equal(roleCount, await CountAsync("Role"));
        Assert.Equal(userCount, await CountAsync("Users"));
        Assert.Equal(batteryCount, await CountAsync("Battery"));

        foreach (var name in new[] { "ApiRequestRecord", "SwapItemPlan", "ResourceReservation", "StationCredential", "CommandDelivery", "OperationAudit" })
            Assert.Equal(0, await CountAsync(name));

        await fixture.InDatabase(async db =>
        {
            Assert.Equal(0, await db.ApiRequestRecords.CountAsync());
            Assert.Equal(0, await db.SwapItemPlans.CountAsync());
            Assert.Equal(0, await db.ResourceReservations.CountAsync());
            Assert.Equal(0, await db.StationCredentials.CountAsync());
            Assert.Equal(0, await db.CommandDeliveries.CountAsync());
            Assert.Equal(0, await db.OperationAudits.CountAsync());
        });
    }
}
