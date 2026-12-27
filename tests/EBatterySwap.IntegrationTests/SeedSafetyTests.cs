using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace EBatterySwap.IntegrationTests;

public sealed class SeedSafetyTests(ApiFixture fixture) : IClassFixture<ApiFixture>
{
    [Fact]
    public async Task Repeated_seed_preserves_legacy_identifiers_and_ended_assignments()
    {
        await fixture.InDatabase(async db =>
        {
            foreach (var user in await db.Users.ToListAsync()) user.Email = "  " + user.Email.ToUpperInvariant();
            var vehicle = await db.Vehicles.SingleAsync(); vehicle.LicensePlate = "  " + vehicle.LicensePlate;
            foreach (var assignment in await db.BatteryAssignments.ToListAsync()) assignment.EndedAt = DateTime.UtcNow;
            await db.SaveChangesAsync();
        });
        await using var connection = new SqlConnection(fixture.Connection);
        await connection.OpenAsync();
        var databaseName = new SqlConnectionStringBuilder(fixture.Connection).InitialCatalog;
        var seed = (await File.ReadAllTextAsync(Path.Combine(AppContext.BaseDirectory, "seed-data.sql")))
            .Replace("USE E_BatterySwap;", $"USE [{databaseName}];", StringComparison.Ordinal);
        foreach (var batch in System.Text.RegularExpressions.Regex.Split(seed, @"^\s*GO\s*$", System.Text.RegularExpressions.RegexOptions.Multiline))
            if (!string.IsNullOrWhiteSpace(batch)) await new SqlCommand(batch, connection).ExecuteNonQueryAsync();
        await fixture.InDatabase(async db =>
        {
            Assert.Equal(2, await db.Users.CountAsync());
            Assert.Equal(1, await db.Vehicles.CountAsync());
            Assert.Equal(0, await db.BatteryAssignments.CountAsync(x => x.EndedAt == null));
        });
    }
}
