using EBatterySwap.Domain.Entities;

namespace EBatterySwap.Application.Interfaces;

public interface IIdempotencyRepository
{
    Task<ApiRequestRecord?> FindAsync(string scope, string operation, string key, CancellationToken ct);
    void Add(ApiRequestRecord record);
}
