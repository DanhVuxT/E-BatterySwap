using System.Security.Cryptography;
using System.Text;
using EBatterySwap.Application.Interfaces;
using EBatterySwap.Domain.Entities;
using EBatterySwap.Domain.Enums;
using EBatterySwap.Infrastructure.Persistence;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
namespace EBatterySwap.Infrastructure.Security;
public sealed class AccountRecovery(ApplicationDbContext db, IUnitOfWork work, IPasswordService passwords,
    IDataProtectionProvider protection, IOptions<JwtOptions> jwt) : IAccountRecovery
{
    public const string ProtectionPurpose = "EBS.AccountMail.v1";
    private string Digest(long userId,string purpose,string code) => Convert.ToHexString(HMACSHA256.HashData(
        Encoding.UTF8.GetBytes(jwt.Value.SigningKey),Encoding.UTF8.GetBytes($"{userId}:{purpose}:{code}")));
    public Task SendAsync(string email,string purpose,CancellationToken ct) => work.ExecuteSerializableAsync(async token=>
    {
        if(purpose is not ("VERIFY" or "RESET")) throw new ArgumentException("Invalid purpose");
        var normalized=email.Trim().ToUpperInvariant();
        var user=await db.Users.Include(x=>x.Role).SingleOrDefaultAsync(x=>x.Email.Trim().ToUpper()==normalized,token);
        if(user is null || user.Status!=UserStatus.Active || !user.Role.IsActive)return false;
        var now=DateTime.UtcNow;
        var recent=await db.AccountChallenges.Where(x=>x.UserId==user.UserId && x.Purpose==purpose).OrderByDescending(x=>x.CreatedAt).FirstOrDefaultAsync(token);
        if(recent is not null && recent.CreatedAt>now.AddSeconds(-60))return false;
        if(await db.AccountChallenges.CountAsync(x=>x.UserId==user.UserId && x.CreatedAt>now.AddHours(-1),token)>=10)return false;
        await QueueChallengeAsync(user,purpose,now,token);return true;
    },ct);
    public async Task QueueVerificationForNewUserAsync(long userId,CancellationToken ct)
    {
        if(db.Database.CurrentTransaction is null)throw new InvalidOperationException("Registration verification requires the registration transaction.");
        var user=await db.Users.SingleAsync(x=>x.UserId==userId,ct);
        if(await db.AccountChallenges.AnyAsync(x=>x.UserId==userId,ct))throw new InvalidOperationException("New account already has challenges.");
        await QueueChallengeAsync(user,"VERIFY",DateTime.UtcNow,ct);
    }
    private async Task QueueChallengeAsync(User user,string purpose,DateTime now,CancellationToken token)
    {
        var old=await db.AccountChallenges.Where(x=>x.UserId==user.UserId && x.Purpose==purpose && x.ConsumedAt==null).ToListAsync(token);
        foreach(var x in old)x.ConsumedAt=now;
        var code=RandomNumberGenerator.GetInt32(100_000_000).ToString("D8",System.Globalization.CultureInfo.InvariantCulture);
        var challenge=new AccountChallenge {Id=Guid.NewGuid(),UserId=user.UserId,Purpose=purpose,Digest=Digest(user.UserId,purpose,code),CreatedAt=now,ExpiresAt=now.AddMinutes(purpose=="RESET"?10:30)};
        db.AccountChallenges.Add(challenge);
        db.AccountMails.Add(new AccountMail {Id=Guid.NewGuid(),ChallengeId=challenge.Id,Recipient=user.Email,CreatedAt=now,NextAttemptAt=now,
            ProtectedBody=protection.CreateProtector(ProtectionPurpose).Protect($"Mã {(purpose=="RESET"?"đặt lại mật khẩu":"xác minh email")} E-BatterySwap: {code}. Mã có hiệu lực {(purpose=="RESET"?10:30)} phút. Không chia sẻ mã này.")});
        await db.SaveChangesAsync(token);
    }
    public Task<bool> ConfirmAsync(string email,string code,string purpose,string? newPassword,CancellationToken ct) => work.ExecuteSerializableAsync(async token=>
    {
        if(purpose is not ("VERIFY" or "RESET"))return false;
        if(purpose=="RESET" && (newPassword is null || newPassword.Length is <8 or >128))return false;
        var normalized=email.Trim().ToUpperInvariant();
        var user=await db.Users.Include(x=>x.Role).SingleOrDefaultAsync(x=>x.Email.Trim().ToUpper()==normalized,token);
        if(user is null || user.Status!=UserStatus.Active || !user.Role.IsActive)return false;
        var now=DateTime.UtcNow;
        var item=await db.AccountChallenges.Where(x=>x.UserId==user.UserId && x.Purpose==purpose).OrderByDescending(x=>x.CreatedAt).FirstOrDefaultAsync(token);
        if(item is null || item.ConsumedAt!=null || item.ExpiresAt<=now || item.Attempts>=5)return false;
        item.Attempts++;
        var valid=code.Length==8 && CryptographicOperations.FixedTimeEquals(Encoding.ASCII.GetBytes(item.Digest),Encoding.ASCII.GetBytes(Digest(user.UserId,purpose,code)));
        if(valid){item.ConsumedAt=now;item.SucceededAt=now;if(purpose=="RESET"){user.PasswordHash=passwords.Hash(newPassword!);user.UpdatedAt=now;}}
        else if(item.Attempts>=5)item.ConsumedAt=now;
        await db.SaveChangesAsync(token);return valid;
    },ct);
    public Task<bool> IsVerifiedAsync(long id,CancellationToken ct)=>db.AccountChallenges.AnyAsync(x=>x.UserId==id && x.Purpose=="VERIFY" && x.SucceededAt!=null,ct);
    public async Task<bool> IsRevokedAsync(string jti,CancellationToken ct)
    {
        try{return await db.RevokedSessions.AnyAsync(x=>x.Id==jti && x.ExpiresAt>DateTime.UtcNow,ct);}
        catch(Exception ex) when(SqlAvailability.IsUnavailable(ex)){throw new EBatterySwap.Application.Common.Exceptions.ServiceUnavailableException(ex);}
    }
    public Task RevokeAsync(string jti,DateTime expires,CancellationToken ct)=>work.ExecuteSerializableAsync(async token=>{
        if(!await db.RevokedSessions.AnyAsync(x=>x.Id==jti,token)){db.RevokedSessions.Add(new RevokedSession{Id=jti,ExpiresAt=expires});await db.SaveChangesAsync(token);}return true;
    },ct);
}
