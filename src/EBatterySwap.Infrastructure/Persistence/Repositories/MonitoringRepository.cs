using EBatterySwap.Application.Interfaces;
using EBatterySwap.Application.Common.Policy;
using EBatterySwap.Domain.Entities;
using EBatterySwap.Domain.Enums;
using Microsoft.EntityFrameworkCore;

namespace EBatterySwap.Infrastructure.Persistence.Repositories;

public sealed class MonitoringRepository(ApplicationDbContext db) : IMonitoringRepository
{
    public Task<StationCommand?> FindCommandAsync(long id, CancellationToken ct) =>
        db.StationCommands.SingleOrDefaultAsync(x => x.CommandId == id, ct);
    public async Task<(IReadOnlyList<StationCommand> Items, int Total)> ListCommandsAsync(long? stationId, int page, int pageSize, CancellationToken ct)
    {
        var q = db.StationCommands.AsNoTracking().AsQueryable();
        if (stationId.HasValue) q = q.Where(x => x.StationId == stationId.Value);
        return (await q.OrderByDescending(x => x.CreatedAt).ThenByDescending(x => x.CommandId)
            .Skip((page - 1) * pageSize).Take(pageSize).ToListAsync(ct), await q.CountAsync(ct));
    }
    public Task<CommandDelivery?> FindDeliveryAsync(long commandId, CancellationToken ct) =>
        db.CommandDeliveries.SingleOrDefaultAsync(x => x.CommandId == commandId, ct);
    public Task<StationEvent?> FindEventAsync(long id, CancellationToken ct) =>
        db.StationEvents.AsNoTracking().SingleOrDefaultAsync(x => x.EventId == id, ct);
    public async Task<(IReadOnlyList<StationEvent> Items, int Total)> ListEventsAsync(long? stationId, int page, int pageSize, CancellationToken ct)
    {
        var q = db.StationEvents.AsNoTracking().AsQueryable();
        if (stationId.HasValue) q = q.Where(x => x.StationId == stationId.Value);
        return (await q.OrderByDescending(x => x.ReceivedAt).ThenByDescending(x => x.EventId)
            .Skip((page - 1) * pageSize).Take(pageSize).ToListAsync(ct), await q.CountAsync(ct));
    }
    public Task<Alert?> FindAlertAsync(long id, CancellationToken ct) =>
        db.Alerts.SingleOrDefaultAsync(x => x.AlertId == id, ct);
    public async Task<(IReadOnlyList<Alert> Items, int Total)> ListAlertsAsync(long? stationId, int page, int pageSize, CancellationToken ct)
    {
        var q = db.Alerts.AsNoTracking().AsQueryable();
        if (stationId.HasValue) q = q.Where(x => x.StationId == stationId.Value);
        return (await q.OrderByDescending(x => x.CreatedAt).ThenByDescending(x => x.AlertId)
            .Skip((page - 1) * pageSize).Take(pageSize).ToListAsync(ct), await q.CountAsync(ct));
    }
    public async Task<(int Online, int Offline, int OpenSwaps, int ActiveCharges, int UnresolvedAlerts)> SummaryAsync(CancellationToken ct)
    {
        var online = await db.Stations.CountAsync(x => x.ConnectionStatus == StationConnectionStatus.Online, ct);
        var offline = await db.Stations.CountAsync(x => x.ConnectionStatus == StationConnectionStatus.Offline, ct);
        var swaps = await db.SwapSessions.CountAsync(x => x.EndedAt == null, ct);
        var charges = await db.ChargingSessions.CountAsync(x => x.Status == ChargingSessionStatus.Charging, ct);
        var alerts = await db.Alerts.CountAsync(x => x.Status != AlertStatus.Resolved, ct);
        return (online, offline, swaps, charges, alerts);
    }
    public Task<int> CountReadyBatteriesAsync(DateTime telemetryCutoff, OperationalPolicyOptions policy, CancellationToken ct) =>
        db.Batteries.CountAsync(b => b.LocationType == BatteryLocationType.Slot && b.CurrentSlotId != null &&
            b.CurrentSlot!.Station.OperationalStatus == StationOperationalStatus.Active &&
            b.CurrentSlot.Station.ConnectionStatus == StationConnectionStatus.Online &&
            b.CurrentSlot.OperationalStatus == SlotOperationalStatus.Available &&
            b.CurrentSlot.DoorStatus == SlotDoorStatus.Closed && b.CurrentSlot.LockStatus == SlotLockStatus.Locked &&
            b.OperationalStatus == BatteryOperationalStatus.Normal &&
            b.Soc >= policy.MinimumIssueSoc && b.Soh >= policy.MinimumIssueSoh &&
            b.Temperature >= policy.MinimumTemperature && b.Temperature <= policy.MaximumTemperature &&
            b.LastTelemetryAt >= telemetryCutoff &&
            !db.BatteryAssignments.Any(a => a.BatteryId == b.BatteryId && a.EndedAt == null) &&
            !db.ChargingSessions.Any(c => c.BatteryId == b.BatteryId && c.Status == ChargingSessionStatus.Charging) &&
            !db.ResourceReservations.Any(r => r.ReleasedAt == null &&
                ((r.ResourceType == "BATTERY" && r.ResourceId == b.BatteryId) ||
                 (r.ResourceType == "SLOT" && r.ResourceId == b.CurrentSlotId))), ct);
}
