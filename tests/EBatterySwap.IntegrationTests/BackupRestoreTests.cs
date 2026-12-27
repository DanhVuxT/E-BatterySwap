using EBatterySwap.Domain.Entities;
using EBatterySwap.Infrastructure.BackgroundJobs;
using EBatterySwap.Infrastructure.Persistence;
using EBatterySwap.Infrastructure.Security;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Xunit;

namespace EBatterySwap.IntegrationTests;

public sealed class BackupRestoreTests(ApiFixture fixture) : IClassFixture<ApiFixture>
{
    [Fact]
    public async Task Sql_backup_and_copied_key_ring_restore_history_and_deliver_pending_mail()
    {
        var suffix = Guid.NewGuid().ToString("N");
        var clone = "EBS_Restore_" + suffix;
        var source = new SqlConnectionStringBuilder(fixture.Connection).InitialCatalog;
        var root = Path.Combine(Path.GetTempPath(), "ebs-restore-" + suffix);
        var originalKeys = Directory.CreateDirectory(Path.Combine(root, "original"));
        var copiedKeys = Directory.CreateDirectory(Path.Combine(root, "copied"));
        var provider = DataProtectionProvider.Create(originalKeys, b => b.SetApplicationName("E-BatterySwap"));
        var challengeId = Guid.NewGuid(); var mailId = Guid.NewGuid();
        var marker = "Backup restore test payload " + suffix;
        int users = 0, assignments = 0;
        await fixture.InDatabase(async db =>
        {
            users = await db.Users.CountAsync(); assignments = await db.BatteryAssignments.CountAsync();
            var user = await db.Users.FirstAsync();
            db.AccountChallenges.Add(new AccountChallenge { Id = challengeId, UserId = user.UserId, Purpose = "VERIFY",
                Digest = new string('a',64), CreatedAt = DateTime.UtcNow, ExpiresAt = DateTime.UtcNow.AddMinutes(10) });
            db.AccountMails.Add(new AccountMail { Id = mailId, ChallengeId = challengeId, Recipient = "restore@test.local",
                ProtectedBody = provider.CreateProtector(AccountRecovery.ProtectionPurpose).Protect(marker),
                CreatedAt = DateTime.UtcNow, NextAttemptAt = DateTime.UtcNow });
            await db.SaveChangesAsync();
        });
        foreach (var file in originalKeys.GetFiles()) File.Copy(file.FullName, Path.Combine(copiedKeys.FullName, file.Name));
        var builder = new SqlConnectionStringBuilder(fixture.Connection) { InitialCatalog = "master" };
        await using var master = new SqlConnection(builder.ConnectionString); await master.OpenAsync();
        async Task Execute(string sql) => await new SqlCommand(sql, master) { CommandTimeout = 120 }.ExecuteNonQueryAsync();
        try
        {
            var logical = new List<(string Name, string Type)>();
            await using (var command = new SqlCommand($"SELECT name,type_desc FROM [{source}].sys.database_files", master))
            await using (var reader = await command.ExecuteReaderAsync())
                while (await reader.ReadAsync()) logical.Add((reader.GetString(0), reader.GetString(1)));
            var backup = "/var/opt/mssql/data/" + clone + ".bak";
            await Execute($"BACKUP DATABASE [{source}] TO DISK=N'{backup}' WITH COPY_ONLY, INIT;");
            var moves = string.Join(",", logical.Select((f,i) => $"MOVE N'{f.Name.Replace("'","''")}' TO N'/var/opt/mssql/data/{clone}_{i}.{(f.Type=="LOG"?"ldf":"mdf")}'"));
            await Execute($"RESTORE DATABASE [{clone}] FROM DISK=N'{backup}' WITH {moves};");
            builder.InitialCatalog = clone;
            await using var restored = new ApplicationDbContext(new DbContextOptionsBuilder<ApplicationDbContext>().UseSqlServer(builder.ConnectionString).Options);
            Assert.Equal(users, await restored.Users.CountAsync());
            Assert.Equal(assignments, await restored.BatteryAssignments.CountAsync());
            Assert.Equal(24, await restored.Database.SqlQueryRaw<int>("SELECT COUNT(*) AS Value FROM sys.tables WHERE is_ms_shipped=0").SingleAsync());
            var copy = DataProtectionProvider.Create(copiedKeys, b => b.SetApplicationName("E-BatterySwap"));
            Assert.Equal(marker, copy.CreateProtector(AccountRecovery.ProtectionPurpose).Unprotect((await restored.AccountMails.FindAsync(mailId))!.ProtectedBody));
            var config = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string,string?> {
                ["Mail:Host"] = Environment.GetEnvironmentVariable("TestMailHost") ?? "localhost", ["Mail:Port"] = "1025" }).Build();
            await new AccountMailDispatcher(restored, copy, config).SendOneAsync(CancellationToken.None);
            restored.ChangeTracker.Clear();
            var delivered = await restored.AccountMails.FindAsync(mailId);
            Assert.NotNull(delivered!.SentAt); Assert.Empty(delivered.ProtectedBody);
        }
        finally
        {
            SqlConnection.ClearAllPools();
            await Execute($"IF DB_ID(N'{clone}') IS NOT NULL BEGIN ALTER DATABASE [{clone}] SET SINGLE_USER WITH ROLLBACK IMMEDIATE; DROP DATABASE [{clone}]; END");
            if (Path.GetFullPath(root).StartsWith(Path.GetFullPath(Path.GetTempPath()), StringComparison.Ordinal)) Directory.Delete(root, true);
        }
        // The backup is confined to the disposable core-test SQL volume, never the development database.
    }
}
