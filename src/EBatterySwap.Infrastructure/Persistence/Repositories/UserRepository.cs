using EBatterySwap.Application.Interfaces;
using EBatterySwap.Domain.Entities;
using Microsoft.EntityFrameworkCore;
using EBatterySwap.Application.Common.Exceptions;
namespace EBatterySwap.Infrastructure.Persistence.Repositories;
public sealed class UserRepository(ApplicationDbContext db) : IUserRepository
{
    public async Task<(IReadOnlyList<EBatterySwap.Application.Features.Users.DTOs.CustomerContactDto> Items, int Total)> ListCustomersAsync(int page, int pageSize, string? search, CancellationToken ct)
    {
        var q = db.Users.AsNoTracking().Where(x => x.Role.RoleCode == "CUSTOMER");
        if (!string.IsNullOrWhiteSpace(search))
        {
            var term = search.Trim(); var numeric = long.TryParse(term, out var userId);
            q = q.Where(x => x.FullName.Contains(term) || x.Email.Contains(term) ||
                (x.PhoneNumber != null && x.PhoneNumber.Contains(term)) || (numeric && x.UserId == userId));
        }
        var total = await q.CountAsync(ct);
        var items = await q.OrderBy(x => x.UserId).Skip((page - 1) * pageSize).Take(pageSize)
            .Select(x => new EBatterySwap.Application.Features.Users.DTOs.CustomerContactDto(x.UserId, x.FullName, x.Email, x.PhoneNumber)).ToListAsync(ct);
        return (items, total);
    }
    public async Task<User?> FindByEmailAsync(string email, CancellationToken ct)
    {
        try { return await db.Users.Include(x => x.Role).SingleOrDefaultAsync(x => x.Email.Trim().ToUpper() == email, ct); }
        catch (Exception ex) when (SqlAvailability.IsUnavailable(ex)) { throw new ServiceUnavailableException(ex); }
    }
    public async Task<User?> FindByIdAsync(long id, CancellationToken ct)
    {
        try { return await db.Users.Include(x => x.Role).SingleOrDefaultAsync(x => x.UserId == id, ct); }
        catch (Exception ex) when (SqlAvailability.IsUnavailable(ex)) { throw new ServiceUnavailableException(ex); }
    }
    public async Task<(IReadOnlyList<User> Items, int Total)> ListAsync(int page, int pageSize, CancellationToken ct)
        => await ListAsync(page, pageSize, null, null, ct);
    public async Task<(IReadOnlyList<User> Items, int Total)> ListAsync(int page, int pageSize, string? role, string? status, CancellationToken ct)
    {
        var query = db.Users.AsNoTracking().Include(x => x.Role).AsQueryable();
        if (!string.IsNullOrWhiteSpace(role)) query = query.Where(x => x.Role.RoleCode == role);
        if (!string.IsNullOrWhiteSpace(status)) query = query.Where(x => x.Status == Enum.Parse<EBatterySwap.Domain.Enums.UserStatus>(status, true));
        var total = await query.CountAsync(ct);
        var items = await query.OrderBy(x => x.UserId).Skip((page - 1) * pageSize).Take(pageSize).ToListAsync(ct);
        return (items, total);
    }
    public void Add(User user) => db.Users.Add(user);
}
