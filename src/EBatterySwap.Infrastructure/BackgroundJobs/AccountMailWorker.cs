using System.Net;
using System.Net.Mail;
using EBatterySwap.Infrastructure.Persistence;
using EBatterySwap.Infrastructure.Security;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
namespace EBatterySwap.Infrastructure.BackgroundJobs;
public sealed class AccountMailWorker(IServiceScopeFactory scopes,IConfiguration config,ILogger<AccountMailWorker> logger):BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        if(!config.GetValue<bool>("Mail:Enabled"))return;
        while(!stoppingToken.IsCancellationRequested)
        {
            try{using var scope=scopes.CreateScope();await scope.ServiceProvider.GetRequiredService<AccountMailDispatcher>().SendOneAsync(stoppingToken);}
            catch(OperationCanceledException) when(stoppingToken.IsCancellationRequested){break;}
            catch(Exception){logger.LogWarning("Mail dispatcher could not complete an attempt; delivery will be retried within its limit.");}
            try{await Task.Delay(3000,stoppingToken);}catch(OperationCanceledException){break;}
        }
    }
}
public sealed class AccountMailDispatcher(ApplicationDbContext db,IDataProtectionProvider protection,IConfiguration config)
{
    public async Task SendOneAsync(CancellationToken ct)
    {
        var now=DateTime.UtcNow;
        await db.RevokedSessions.Where(x=>x.ExpiresAt<=now).ExecuteDeleteAsync(ct);
        await db.AccountMails.Where(x=>x.SentAt==null && x.ProtectedBody!="" &&
            db.AccountChallenges.Any(c=>c.Id==x.ChallengeId && c.ExpiresAt<=now))
            .ExecuteUpdateAsync(setters=>setters.SetProperty(x=>x.ProtectedBody,"").SetProperty(x=>x.Attempts,5),ct);
        var item=await db.AccountMails.Where(x=>x.SentAt==null && x.Attempts<5 && x.NextAttemptAt<=now).OrderBy(x=>x.CreatedAt).FirstOrDefaultAsync(ct);
        if(item is null)return;
        var challenge=await db.AccountChallenges.SingleAsync(x=>x.Id==item.ChallengeId,ct);
        item.Attempts++;item.NextAttemptAt=now.AddSeconds(Math.Pow(2,item.Attempts)*15);
        if(challenge.ExpiresAt<=now || challenge.ConsumedAt!=null){item.ProtectedBody="";item.Attempts=5;await db.SaveChangesAsync(ct);return;}
        // Persist the attempt before sending. A crash may deliver the same code twice, never a new challenge.
        await db.SaveChangesAsync(ct);
        using var smtp=new SmtpClient(config["Mail:Host"]??"localhost",config.GetValue<int?>("Mail:Port")??1025){EnableSsl=config.GetValue<bool>("Mail:UseTls"),Timeout=10000};
        if(!string.IsNullOrEmpty(config["Mail:Username"]))smtp.Credentials=new NetworkCredential(config["Mail:Username"],config["Mail:Password"]);
        using var message=new MailMessage(config["Mail:From"]??"noreply@ebatteryswap.local",item.Recipient,"E-BatterySwap — Xác thực tài khoản",protection.CreateProtector(AccountRecovery.ProtectionPurpose).Unprotect(item.ProtectedBody));
        await smtp.SendMailAsync(message,ct);item.SentAt=DateTime.UtcNow;item.ProtectedBody="";await db.SaveChangesAsync(ct);
    }
}
