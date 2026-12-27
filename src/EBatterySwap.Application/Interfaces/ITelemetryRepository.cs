using EBatterySwap.Domain.Entities;

namespace EBatterySwap.Application.Interfaces;

public interface ITelemetryRepository
{
    Task<(IReadOnlyList<BatteryTelemetry> Items, int Total)> ListRangeAsync(long batteryId,
        DateTime from, DateTime to, int page, int pageSize, CancellationToken ct);
    Task<Battery?> FindBatteryAsync(long batteryId, CancellationToken ct);
    Task<(IReadOnlyList<BatteryTelemetry> Items, int Total)> ListAsync(long batteryId,
        int page, int pageSize, CancellationToken ct);
    Task<BatteryTelemetry?> LatestAsync(long batteryId, CancellationToken ct);
    void Add(BatteryTelemetry telemetry);
}
