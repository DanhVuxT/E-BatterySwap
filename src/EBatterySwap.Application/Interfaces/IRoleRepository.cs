using EBatterySwap.Domain.Entities;
namespace EBatterySwap.Application.Interfaces;
public interface IRoleRepository
{
    Task<Role?> FindByCodeAsync(string code, CancellationToken ct);
    Task<IReadOnlyList<Role>> ListAsync(CancellationToken ct);
}
