using EBatterySwap.Domain.Entities;
using EBatterySwap.Infrastructure.BackgroundJobs;
using EBatterySwap.Infrastructure.Persistence;
using EBatterySwap.Infrastructure.Security;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Xunit;

namespace EBatterySwap.IntegrationTests;

public sealed class MailRetryScheduleTests(ApiFixture fixture) : IClassFixture<ApiFixture>
{
    [Fact, Trait("Category", "LongRunning")]
    public async Task Real_backoff_reaches_five_failed_attempts_and_stops_without_advancing_database_clock()
    {
        var directory = Directory.CreateDirectory(Path.Combine(Path.GetTempPath(), "ebs-mail-schedule-" + Guid.NewGuid().ToString("N")));
        try
        {
            var provider = DataProtectionProvider.Create(directory);
            var mailId = Guid.NewGuid(); var challengeId = Guid.NewGuid();
            var options = new DbContextOptionsBuilder<ApplicationDbContext>().UseSqlServer(fixture.Connection).Options;
            await using var db = new ApplicationDbContext(options);
            db.AccountChallenges.Add(new AccountChallenge { Id=challengeId, UserId=await db.Users.Select(x=>x.UserId).FirstAsync(),
                Purpose="VERIFY", Digest=new string('a',64), CreatedAt=DateTime.UtcNow, ExpiresAt=DateTime.UtcNow.AddMinutes(20) });
            db.AccountMails.Add(new AccountMail { Id=mailId, ChallengeId=challengeId, Recipient="schedule@test.local",
                ProtectedBody=provider.CreateProtector(AccountRecovery.ProtectionPurpose).Protect("Private schedule fixture"),
                CreatedAt=DateTime.UtcNow, NextAttemptAt=DateTime.UtcNow });
            await db.SaveChangesAsync();
            // Port 1 deliberately refuses SMTP. Never stop any shared or development mail service.
            var config = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string,string?> {
                ["Mail:Host"]="127.0.0.1", ["Mail:Port"]="1" }).Build();
            var dispatcher = new AccountMailDispatcher(db, provider, config);
            for(var attempt=1;attempt<=5;attempt++)
            {
                db.ChangeTracker.Clear();var before=await db.AccountMails.SingleAsync(x=>x.Id==mailId);
                while(DateTime.UtcNow<before.NextAttemptAt)await Task.Delay(TimeSpan.FromMilliseconds(Math.Min(3000,Math.Max(1,(before.NextAttemptAt-DateTime.UtcNow).TotalMilliseconds))));
                var started=DateTime.UtcNow;
                await Assert.ThrowsAsync<System.Net.Mail.SmtpException>(()=>dispatcher.SendOneAsync(CancellationToken.None));
                db.ChangeTracker.Clear();var stored=await db.AccountMails.SingleAsync(x=>x.Id==mailId);
                Assert.Equal(attempt,stored.Attempts);Assert.Null(stored.SentAt);
                Assert.InRange((stored.NextAttemptAt-started).TotalSeconds,Math.Pow(2,attempt)*15-1,Math.Pow(2,attempt)*15+5);
                Console.WriteLine($"Natural SMTP attempt {attempt}/5 persisted with policy delay.");
            }
            await Task.Delay(3500);await dispatcher.SendOneAsync(CancellationToken.None);
            db.ChangeTracker.Clear();Assert.Equal(5,(await db.AccountMails.SingleAsync(x=>x.Id==mailId)).Attempts);
        }
        finally { directory.Delete(true); }
    }
}
