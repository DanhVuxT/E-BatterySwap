using EBatterySwap.Domain.Entities;
namespace EBatterySwap.Application.Interfaces;
public interface IUserRepository
{
    Task<(IReadOnlyList<EBatterySwap.Application.Features.Users.DTOs.CustomerContactDto> Items, int Total)> ListCustomersAsync(int page, int pageSize, string? search, CancellationToken ct);
    Task<User?> FindByEmailAsync(string normalizedEmail, CancellationToken ct);
    Task<User?> FindByIdAsync(long id, CancellationToken ct);
    Task<(IReadOnlyList<User> Items, int Total)> ListAsync(int page, int pageSize, CancellationToken ct);
    Task<(IReadOnlyList<User> Items, int Total)> ListAsync(int page, int pageSize, string? role, string? status, CancellationToken ct);
    void Add(User user);
}
