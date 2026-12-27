using System.Net;
using System.Net.Http.Json;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace EBatterySwap.IntegrationTests;
public sealed class RegistrationOutboxTests(ApiFixture fixture) : IClassFixture<ApiFixture>
{
    [Fact]
    public async Task Registration_queues_verification_once_and_outbox_failure_rolls_back_the_account()
    {
        using var client = fixture.CreateClient(new() { BaseAddress = new Uri("https://localhost") });
        var tag = Guid.NewGuid().ToString("N"); var email = tag + "@test.local";
        var body = new { email, password = "12345678", fullName = "Register" };
        Assert.Equal(HttpStatusCode.Created, (await client.PostAsJsonAsync("/api/auth/register", body)).StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, (await client.PostAsJsonAsync("/api/auth/register", body)).StatusCode);
        await fixture.InDatabase(async db =>
        {
            var user = await db.Users.SingleAsync(x => x.Email == email.ToUpper());
            var challenge = await db.AccountChallenges.SingleAsync(x => x.UserId == user.UserId);
            Assert.Equal("VERIFY", challenge.Purpose);
            var mail = await db.AccountMails.SingleAsync(x => x.ChallengeId == challenge.Id);
            Assert.NotEmpty(mail.ProtectedBody); Assert.DoesNotContain("Mã xác minh", mail.ProtectedBody);
        });
        const string failing = "outbox-failure@test.local";
        await fixture.InDatabase(db => db.Database.ExecuteSqlRawAsync("ALTER TABLE dbo.AccountMail ADD CONSTRAINT CK_Test_OutboxFailure CHECK (Recipient <> N'OUTBOX-FAILURE@TEST.LOCAL');"));
        try
        {
            Assert.Equal(HttpStatusCode.InternalServerError, (await client.PostAsJsonAsync("/api/auth/register", new { email = failing, password = "12345678", fullName = "Rollback" })).StatusCode);
            await fixture.InDatabase(async db => Assert.False(await db.Users.AnyAsync(x => x.Email == failing.ToUpper())));
        }
        finally { await fixture.InDatabase(db => db.Database.ExecuteSqlRawAsync("ALTER TABLE dbo.AccountMail DROP CONSTRAINT CK_Test_OutboxFailure;")); }
    }
}
