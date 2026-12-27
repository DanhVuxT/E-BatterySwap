using EBatterySwap.Application.Interfaces;
using EBatterySwap.Domain.Entities;
using Microsoft.EntityFrameworkCore;
namespace EBatterySwap.Infrastructure.Persistence.Repositories;
public sealed class RoleRepository(ApplicationDbContext db) : IRoleRepository
{
    public Task<Role?> FindByCodeAsync(string code, CancellationToken ct) => db.Roles.SingleOrDefaultAsync(x => x.RoleCode == code, ct);
    public async Task<IReadOnlyList<Role>> ListAsync(CancellationToken ct) =>
        await db.Roles.AsNoTracking().OrderBy(x => x.RoleId).ToListAsync(ct);
}
