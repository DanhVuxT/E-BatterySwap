using EBatterySwap.Domain.Entities;
using EBatterySwap.Domain.Enums;
using EBatterySwap.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using System.Data.Common;
using Xunit;

namespace EBatterySwap.IntegrationTests;

public sealed class Stage4TransactionRetryTests(ApiFixture fixture) : IClassFixture<ApiFixture>
{
    private sealed class LostCommitAcknowledgement : DbTransactionInterceptor
    {
        private bool lost;
        public override Task TransactionCommittedAsync(DbTransaction transaction, TransactionEndEventData eventData,
            CancellationToken cancellationToken = default)
        {
            if (!lost) { lost = true; throw new TimeoutException("Injected lost acknowledgement AFTER SQL commit."); }
            return Task.CompletedTask;
        }
    }

    [Fact]
    public async Task Committed_but_unacknowledged_request_retries_from_durable_receipt_without_duplicate_insert()
    {
        var key = Guid.NewGuid().ToString("N");
        var serial = "COMMIT-" + key[..16];
        var options = new DbContextOptionsBuilder<ApplicationDbContext>()
            .UseSqlServer(fixture.Connection, sql => sql.EnableRetryOnFailure(2, TimeSpan.Zero, null))
            .AddInterceptors(new LostCommitAcknowledgement()).Options;
        await using var db = new ApplicationDbContext(options);
        var unit = new UnitOfWork(db);
        var attempts = 0;
        var id = await unit.ExecuteSerializableAsync(async ct =>
        {
            attempts++;
            Assert.Empty(db.ChangeTracker.Entries());
            var receipt = await db.ApiRequestRecords.SingleOrDefaultAsync(x => x.ActorScope == "TEST:COMMIT" && x.IdempotencyKey == key, ct);
            if (receipt is not null) return receipt.ResourceId!.Value;
            var battery = new Battery { SerialNumber = serial, LocationType = BatteryLocationType.Storage,
                OperationalStatus = BatteryOperationalStatus.Normal, CreatedAt = DateTime.UtcNow };
            db.Batteries.Add(battery);
            await unit.SaveChangesAsync(ct);
            db.ApiRequestRecords.Add(new ApiRequestRecord { ActorScope = "TEST:COMMIT", OperationCode = "COMMIT_TEST",
                IdempotencyKey = key, RequestHash = new string('a', 64), ResourceType = "Battery", ResourceId = battery.BatteryId,
                ResponseStatus = 201, ResponseJson = "{}", CreatedAt = DateTime.UtcNow, ExpiresAt = DateTime.UtcNow.AddHours(1) });
            await unit.SaveChangesAsync(ct);
            return battery.BatteryId;
        }, CancellationToken.None);
        Assert.Equal(2, attempts);
        await fixture.InDatabase(async verify =>
        {
            Assert.Equal(id, (await verify.Batteries.SingleAsync(x => x.SerialNumber == serial)).BatteryId);
            Assert.Equal(1, await verify.ApiRequestRecords.CountAsync(x => x.ActorScope == "TEST:COMMIT" && x.IdempotencyKey == key));
        });
    }

    [Fact]
    public async Task Retry_after_saved_insert_rolls_back_and_uses_fresh_entities()
    {
        var serial = "RETRY-" + Guid.NewGuid().ToString("N")[..16];
        var options = new DbContextOptionsBuilder<ApplicationDbContext>()
            .UseSqlServer(fixture.Connection, sql => sql.EnableRetryOnFailure(2, TimeSpan.Zero, null)).Options;
        await using var db = new ApplicationDbContext(options);
        var unit = new UnitOfWork(db);
        var attempts = 0;
        var id = await unit.ExecuteSerializableAsync(async ct =>
        {
            attempts++;
            Assert.Empty(db.ChangeTracker.Entries());
            var battery = new Battery { SerialNumber = serial, LocationType = BatteryLocationType.Storage,
                OperationalStatus = BatteryOperationalStatus.Normal, CreatedAt = DateTime.UtcNow };
            db.Batteries.Add(battery);
            await unit.SaveChangesAsync(ct);
            if (attempts == 1) throw new TimeoutException("Injected failure after SaveChanges, before commit.");
            return battery.BatteryId;
        }, CancellationToken.None);
        Assert.Equal(2, attempts);
        await fixture.InDatabase(async verify =>
        {
            var stored = await verify.Batteries.SingleAsync(x => x.SerialNumber == serial);
            Assert.Equal(id, stored.BatteryId);
        });
    }
}
