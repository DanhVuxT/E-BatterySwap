using EBatterySwap.Application.Features.Auth.DTOs;
using EBatterySwap.Application.Features.Auth.Validators;
using EBatterySwap.Application.Common.Validation;
using EBatterySwap.Application.Interfaces;
using EBatterySwap.Domain.Entities;
using EBatterySwap.Domain.Enums;
using EBatterySwap.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace EBatterySwap.Infrastructure.Security;

/// <summary>Explicit local CLI operation; never exposed over HTTP.</summary>
public sealed class AdminBootstrapper(ApplicationDbContext db, IPasswordService passwords)
{
    public async Task CreateAsync(string email, string password, CancellationToken ct)
    {
        await ValidationGuard.CheckAsync(new RegisterRequestValidator(), new RegisterRequest(email, password, "Administrator"), ct);
        email = email.Trim().ToUpperInvariant();
        var role = await db.Roles.SingleOrDefaultAsync(x => x.RoleCode == "ADMIN" && x.IsActive, ct)
            ?? throw new InvalidOperationException("Seed an active ADMIN role before bootstrap.");
        var user = await db.Users.SingleOrDefaultAsync(x => x.Email.Trim().ToUpper() == email, ct);
        if (user is not null && (user.RoleId != role.RoleId || user.PasswordHash != "REPLACE_WITH_VALID_PASSWORD_HASH"))
            throw new InvalidOperationException("Bootstrap refuses to overwrite an existing account with real credentials.");
        if (user is null)
        {
            user = new User { Email = email, FullName = "Administrator", RoleId = role.RoleId, CreatedAt = DateTime.UtcNow };
            db.Users.Add(user);
        }
        var hash = passwords.Hash(password);
        if (user.UserId != 0)
        {
            var affected = await db.Users.Where(x => x.UserId == user.UserId && x.RoleId == role.RoleId &&
                x.PasswordHash == "REPLACE_WITH_VALID_PASSWORD_HASH")
                .ExecuteUpdateAsync(setters => setters.SetProperty(x => x.PasswordHash, hash)
                    .SetProperty(x => x.Status, UserStatus.Active).SetProperty(x => x.UpdatedAt, DateTime.UtcNow), ct);
            if (affected != 1) throw new InvalidOperationException("Account credentials changed during bootstrap; refusing to overwrite.");
            return;
        }
        user.PasswordHash = hash;
        user.Status = UserStatus.Active;
        user.UpdatedAt = DateTime.UtcNow;
        await db.SaveChangesAsync(ct);
    }
}
