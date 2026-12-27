using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.RegularExpressions;
using EBatterySwap.Infrastructure.Persistence;
using EBatterySwap.Infrastructure.Security;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Xunit;
namespace EBatterySwap.IntegrationTests;
public sealed class Stage6RecoveryTests(ApiFixture fixture):IClassFixture<ApiFixture>
{
    [Fact] public async Task Outbox_delivers_real_smtp_and_clears_encrypted_payload()
    {
        var(client,email)=await Customer();using(client){
        await fixture.InDatabase(async db=>{foreach(var x in await db.AccountMails.Where(x=>x.SentAt==null).ToListAsync())x.SentAt=DateTime.UtcNow;await db.SaveChangesAsync();});
        await client.PostAsJsonAsync("/api/auth/forgot-password",new{email});
        using var scope=fixture.Services.CreateScope();
        await scope.ServiceProvider.GetRequiredService<EBatterySwap.Infrastructure.BackgroundJobs.AccountMailDispatcher>().SendOneAsync(CancellationToken.None);
        await fixture.InDatabase(async db=>{var mail=await db.AccountMails.Join(db.AccountChallenges,m=>m.ChallengeId,c=>c.Id,(m,c)=>new{m,c}).Where(x=>x.m.Recipient==email.ToUpper()&&x.c.Purpose=="RESET").Select(x=>x.m).SingleAsync();Assert.NotNull(mail.SentAt);Assert.Empty(mail.ProtectedBody);Assert.Equal(1,mail.Attempts);});}
    }
    [Fact] public async Task Concurrent_confirmation_has_only_one_success()
    {
        var(client,email)=await Customer();using(client){await client.PostAsync("/api/auth/email-verification/send",null);var code=await Code(email,"VERIFY");
        var results=await Task.WhenAll(client.PostAsJsonAsync("/api/auth/email-verification/confirm",new{code}),client.PostAsJsonAsync("/api/auth/email-verification/confirm",new{code}));
        Assert.Single(results,x=>x.StatusCode==HttpStatusCode.OK);Assert.Single(results,x=>x.StatusCode==HttpStatusCode.BadRequest);}
    }
    private async Task<(HttpClient Client,string Email)> Customer()
    {
        var client=fixture.CreateClient(new(){BaseAddress=new Uri("https://localhost")});var email=$"recovery-{Guid.NewGuid():N}@example.test";
        Assert.Equal(HttpStatusCode.Created,(await client.PostAsJsonAsync("/api/auth/register",new{email,password="Original_password_123!",fullName="Recovery"})).StatusCode);
        var login=await client.PostAsJsonAsync("/api/auth/login",new{email,password="Original_password_123!"});
        client.DefaultRequestHeaders.Authorization=new AuthenticationHeaderValue("Bearer",(await login.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("data").GetProperty("accessToken").GetString());return(client,email);
    }
    private async Task<string> Code(string email,string purpose)
    {
        using var scope=fixture.Services.CreateScope();var db=scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        var message=await db.AccountMails.Join(db.AccountChallenges,m=>m.ChallengeId,c=>c.Id,(m,c)=>new{m,c}).Join(db.Users,x=>x.c.UserId,u=>u.UserId,(x,u)=>new{x.m,x.c,u.Email}).Where(x=>x.Email==email.ToUpper()&&x.c.Purpose==purpose).OrderByDescending(x=>x.c.CreatedAt).FirstAsync();
        Assert.DoesNotContain("Mã ",message.m.ProtectedBody);
        var body=scope.ServiceProvider.GetRequiredService<IDataProtectionProvider>().CreateProtector(AccountRecovery.ProtectionPurpose).Unprotect(message.m.ProtectedBody);
        return Regex.Match(body,@"\b\d{8}\b").Value;
    }
    [Fact] public async Task Verify_is_single_use_and_does_not_allow_reset()
    {
        var (client,email)=await Customer();using(client){await client.PostAsync("/api/auth/email-verification/send",null);var code=await Code(email,"VERIFY");
        Assert.Equal(HttpStatusCode.BadRequest,(await client.PostAsJsonAsync("/api/auth/reset-password",new{email,code,newPassword="87654321"})).StatusCode);
        Assert.Equal(HttpStatusCode.OK,(await client.PostAsJsonAsync("/api/auth/email-verification/confirm",new{code})).StatusCode);
        Assert.True((await client.GetFromJsonAsync<JsonElement>("/api/auth/email-verification")).GetProperty("data").GetProperty("verified").GetBoolean());
        Assert.Equal(HttpStatusCode.BadRequest,(await client.PostAsJsonAsync("/api/auth/email-verification/confirm",new{code})).StatusCode);}
    }
    [Fact] public async Task Reset_rejects_old_token_and_cannot_replay()
    {
        var (client,email)=await Customer();using(client){await client.PostAsJsonAsync("/api/auth/forgot-password",new{email});var code=await Code(email,"RESET");
        Assert.Equal(HttpStatusCode.OK,(await client.PostAsJsonAsync("/api/auth/reset-password",new{email,code,newPassword="87654321"})).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized,(await client.GetAsync("/api/auth/me")).StatusCode);
        client.DefaultRequestHeaders.Authorization=null;
        Assert.Equal(HttpStatusCode.BadRequest,(await client.PostAsJsonAsync("/api/auth/reset-password",new{email,code,newPassword="Other_password_789!"})).StatusCode);
        Assert.Equal(HttpStatusCode.OK,(await client.PostAsJsonAsync("/api/auth/login",new{email,password="87654321"})).StatusCode);}
    }
    [Fact] public async Task Five_wrong_attempts_disable_code_and_resend_is_throttled()
    {
        var(client,email)=await Customer();using(client){await client.PostAsJsonAsync("/api/auth/forgot-password",new{email});var code=await Code(email,"RESET");
        await client.PostAsJsonAsync("/api/auth/forgot-password",new{email});
        await fixture.InDatabase(async db=>Assert.Equal(1,await db.AccountMails.Join(db.AccountChallenges,m=>m.ChallengeId,c=>c.Id,(m,c)=>new{m,c}).CountAsync(x=>x.m.Recipient==email.ToUpper()&&x.c.Purpose=="RESET")));
        var wrong=code=="00000000"?"11111111":"00000000";
        for(var i=0;i<5;i++)Assert.Equal(HttpStatusCode.BadRequest,(await client.PostAsJsonAsync("/api/auth/reset-password",new{email,code=wrong,newPassword="87654321"})).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest,(await client.PostAsJsonAsync("/api/auth/reset-password",new{email,code,newPassword="87654321"})).StatusCode);}
    }
    [Fact] public async Task Expired_code_is_rejected_and_unknown_email_returns_same_shape()
    {
        var(client,email)=await Customer();using(client){var known=await client.PostAsJsonAsync("/api/auth/forgot-password",new{email});var unknown=await client.PostAsJsonAsync("/api/auth/forgot-password",new{email="unknown@example.test"});Assert.Equal(known.StatusCode,unknown.StatusCode);
        var code=await Code(email,"RESET");await fixture.InDatabase(async db=>{var c=await db.AccountChallenges.SingleAsync(x=>x.Purpose=="RESET"&&x.UserId==db.Users.Where(u=>u.Email==email.ToUpper()).Select(u=>u.UserId).Single());c.ExpiresAt=DateTime.UtcNow.AddMinutes(-1);await db.SaveChangesAsync();});
        Assert.Equal(HttpStatusCode.BadRequest,(await client.PostAsJsonAsync("/api/auth/reset-password",new{email,code,newPassword="87654321"})).StatusCode);}
    }
    [Fact] public async Task Logout_revokes_only_current_session()
    {
        var(client,email)=await Customer();using(client){Assert.Equal(HttpStatusCode.OK,(await client.PostAsync("/api/auth/logout",null)).StatusCode);Assert.Equal(HttpStatusCode.Unauthorized,(await client.GetAsync("/api/auth/me")).StatusCode);
        client.DefaultRequestHeaders.Authorization=null;Assert.Equal(HttpStatusCode.OK,(await client.PostAsJsonAsync("/api/auth/login",new{email,password="Original_password_123!"})).StatusCode);}
    }
}
