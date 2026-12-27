using EBatterySwap.Application.Interfaces;
using EBatterySwap.Domain.Entities;
using Microsoft.EntityFrameworkCore;

namespace EBatterySwap.Infrastructure.Persistence.Repositories;

public sealed class TelemetryRepository(ApplicationDbContext db) : ITelemetryRepository
{
    public async Task<(IReadOnlyList<BatteryTelemetry> Items, int Total)> ListRangeAsync(long batteryId,
        DateTime from, DateTime to, int page, int pageSize, CancellationToken ct)
    {
        var q = db.BatteryTelemetries.AsNoTracking().Where(x => x.BatteryId == batteryId &&
            x.MeasuredAt >= from && x.MeasuredAt <= to);
        return (await q.OrderByDescending(x => x.MeasuredAt).ThenByDescending(x => x.TelemetryId)
            .Skip((page - 1) * pageSize).Take(pageSize).ToListAsync(ct), await q.CountAsync(ct));
    }
    public Task<Battery?> FindBatteryAsync(long batteryId, CancellationToken ct) =>
        db.Batteries.SingleOrDefaultAsync(x => x.BatteryId == batteryId, ct);
    public async Task<(IReadOnlyList<BatteryTelemetry> Items, int Total)> ListAsync(long batteryId,
        int page, int pageSize, CancellationToken ct)
    {
        var q = db.BatteryTelemetries.AsNoTracking().Where(x => x.BatteryId == batteryId);
        return (await q.OrderByDescending(x => x.MeasuredAt).ThenByDescending(x => x.TelemetryId)
            .Skip((page - 1) * pageSize).Take(pageSize).ToListAsync(ct), await q.CountAsync(ct));
    }
    public Task<BatteryTelemetry?> LatestAsync(long batteryId, CancellationToken ct) =>
        db.BatteryTelemetries.AsNoTracking().Where(x => x.BatteryId == batteryId)
            .OrderByDescending(x => x.MeasuredAt).ThenByDescending(x => x.TelemetryId).FirstOrDefaultAsync(ct);
    public void Add(BatteryTelemetry telemetry) => db.BatteryTelemetries.Add(telemetry);
}
