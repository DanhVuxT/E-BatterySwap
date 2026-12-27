using EBatterySwap.Application.Interfaces;
using EBatterySwap.Domain.Entities;
using EBatterySwap.Domain.Enums;
using EBatterySwap.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace EBatterySwap.Infrastructure.Security;

/// <summary>Called only at Development startup; existing accounts are never changed.</summary>
public sealed class DemoAccountSeeder(ApplicationDbContext db, IPasswordService passwords, IUnitOfWork unitOfWork)
{
    public async Task EnsureCreatedAsync(CancellationToken ct)
    {
        await unitOfWork.ExecuteSerializableAsync(async token =>
        {
            foreach (var (email, roleCode, name) in new[]
            {
                ("admin@demo.com", "ADMIN", "Quản trị Demo"),
                ("user@demo.com", "CUSTOMER", "Khách hàng Demo")
            })
            {
                if (await db.Users.AnyAsync(x => x.Email.Trim().ToUpper() == email.ToUpper(), token)) continue;
                var role = await db.Roles.SingleOrDefaultAsync(x => x.RoleCode == roleCode && x.IsActive, token)
                    ?? throw new InvalidOperationException("Apply database schema and active role catalog before starting demo accounts.");
                db.Users.Add(new User
                {
                    Email = email, FullName = name, RoleId = role.RoleId,
                    PasswordHash = passwords.Hash("12345678"), Status = UserStatus.Active,
                    CreatedAt = DateTime.UtcNow
                });
            }
            await unitOfWork.SaveChangesAsync(token);
            return true;
        }, ct);
    }
}
