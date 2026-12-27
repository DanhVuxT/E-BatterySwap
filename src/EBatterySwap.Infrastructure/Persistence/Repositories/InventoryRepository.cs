using EBatterySwap.Application.Features.Inventory;
using EBatterySwap.Application.Interfaces;
using EBatterySwap.Application.Common.Policy;
using EBatterySwap.Domain.Entities;
using EBatterySwap.Domain.Enums;
using Microsoft.EntityFrameworkCore;

namespace EBatterySwap.Infrastructure.Persistence.Repositories;

public sealed class InventoryRepository(ApplicationDbContext db) : IInventoryRepository
{
    public Task<Station?> FindStationAsync(long id, CancellationToken ct) =>
        db.Stations.SingleOrDefaultAsync(x => x.StationId == id, ct);
    public Task<Station?> FindStationByQrAsync(string qr, CancellationToken ct) =>
        db.Stations.AsNoTracking().SingleOrDefaultAsync(x => x.QrIdentifier == qr, ct);
    public Task<Station?> FindStationByCodeAsync(string code, CancellationToken ct) =>
        db.Stations.AsNoTracking().SingleOrDefaultAsync(x => x.StationCode == code, ct);
    public async Task<(IReadOnlyList<Station> Items, int Total)> ListStationsAsync(int page, int pageSize, CancellationToken ct, string? search = null, StationOperationalStatus? status = null, StationListFilter? filter = null)
    {
        var q = db.Stations.AsNoTracking();
        if (!string.IsNullOrWhiteSpace(search)) { var term = search.Trim(); q = q.Where(x => x.StationName.Contains(term) || x.StationCode.Contains(term) || x.Address.Contains(term)); }
        if (status.HasValue) q = q.Where(x => x.OperationalStatus == status.Value);
        if (filter?.ConnectionStatus is { } connection) q = q.Where(x => x.ConnectionStatus == connection);
        if (filter?.HasReadyBatteries is { } hasReady)
        {
            var ready = IssueReadyQuery(filter.TelemetryCutoff, filter.Policy);
            q = q.Where(x => (x.OperationalStatus == StationOperationalStatus.Active && x.ConnectionStatus == StationConnectionStatus.Online &&
                ready.Any(b => b.CurrentSlot!.StationId == x.StationId)) == hasReady);
        }
        if (filter?.Latitude is double latitude && filter.Longitude is double longitude)
        {
            var lat = latitude * Math.PI / 180; var lon = longitude * Math.PI / 180;
            var distances = q.Select(x => new { Station = x, Cosine = x.Latitude.HasValue && x.Longitude.HasValue
                ? (double?)(Math.Sin((double)x.Latitude.Value * Math.PI / 180) * Math.Sin(lat) +
                    Math.Cos((double)x.Latitude.Value * Math.PI / 180) * Math.Cos(lat) * Math.Cos((double)x.Longitude.Value * Math.PI / 180 - lon)) : null })
                .Select(x => new { x.Station, Distance = x.Cosine.HasValue ? (double?)(6371 * Math.Acos(x.Cosine.Value > 1 ? 1 : x.Cosine.Value < -1 ? -1 : x.Cosine.Value)) : null });
            if (filter.RadiusKm is double radius) distances = distances.Where(x => x.Distance.HasValue && x.Distance <= radius);
            var total = await distances.CountAsync(ct);
            var items = await distances.OrderBy(x => x.Distance == null).ThenBy(x => x.Distance).ThenBy(x => x.Station.StationId)
                .Skip((page - 1) * pageSize).Take(pageSize).Select(x => x.Station).ToListAsync(ct);
            return (items, total);
        }
        return (await q.OrderBy(x => x.StationId).Skip((page - 1) * pageSize).Take(pageSize).ToListAsync(ct), await q.CountAsync(ct));
    }
    public Task<bool> StationCodeOrQrExistsAsync(string code, string qr, long? exceptId, CancellationToken ct) =>
        db.Stations.AnyAsync(x => (x.StationCode == code || x.QrIdentifier == qr) && (!exceptId.HasValue || x.StationId != exceptId.Value), ct);
    public Task<bool> StationHasOpenSwapAsync(long stationId, CancellationToken ct) =>
        db.SwapSessions.AnyAsync(x => x.StationId == stationId && x.EndedAt == null, ct);
    public Task<int> CountIssueReadyAsync(long stationId, DateTime telemetryCutoff, OperationalPolicyOptions policy, CancellationToken ct) =>
        IssueReadyQuery(telemetryCutoff, policy).CountAsync(b => b.CurrentSlot!.StationId == stationId, ct);
    private IQueryable<Battery> IssueReadyQuery(DateTime telemetryCutoff, OperationalPolicyOptions policy) =>
        db.Batteries.Where(b => b.CurrentSlotId != null &&
            b.LocationType == BatteryLocationType.Slot && b.OperationalStatus == BatteryOperationalStatus.Normal &&
            b.Soc >= policy.MinimumIssueSoc && b.Soh >= policy.MinimumIssueSoh &&
            b.Temperature >= policy.MinimumTemperature && b.Temperature <= policy.MaximumTemperature &&
            b.LastTelemetryAt >= telemetryCutoff &&
            b.CurrentSlot!.OperationalStatus == SlotOperationalStatus.Available &&
            b.CurrentSlot.DoorStatus == SlotDoorStatus.Closed && b.CurrentSlot.LockStatus == SlotLockStatus.Locked &&
            !db.ResourceReservations.Any(r => r.ReleasedAt == null &&
                ((r.ResourceType == "BATTERY" && r.ResourceId == b.BatteryId) ||
                 (r.ResourceType == "SLOT" && r.ResourceId == b.CurrentSlotId))) &&
            !db.ChargingSessions.Any(c => c.BatteryId == b.BatteryId && c.Status == ChargingSessionStatus.Charging) &&
            !db.BatteryAssignments.Any(a => a.BatteryId == b.BatteryId && a.EndedAt == null));
    public void AddStation(Station station) => db.Stations.Add(station);

    public Task<Slot?> FindSlotAsync(long id, CancellationToken ct) => db.Slots.SingleOrDefaultAsync(x => x.SlotId == id, ct);
    public async Task<(IReadOnlyList<Slot> Items, int Total)> ListSlotsAsync(long stationId, int page, int pageSize, CancellationToken ct)
    {
        var q = db.Slots.AsNoTracking().Where(x => x.StationId == stationId);
        return (await q.OrderBy(x => x.SlotNumber).Skip((page - 1) * pageSize).Take(pageSize).ToListAsync(ct), await q.CountAsync(ct));
    }
    public Task<bool> SlotNumberExistsAsync(long stationId, short number, CancellationToken ct) =>
        db.Slots.AnyAsync(x => x.StationId == stationId && x.SlotNumber == number, ct);
    public async Task<bool> SlotIsBusyAsync(long slotId, CancellationToken ct) =>
        await db.Batteries.AnyAsync(x => x.CurrentSlotId == slotId, ct) || await BusySlotAsync(slotId, ct);
    private async Task<bool> BusySlotAsync(long slotId, CancellationToken ct) =>
        await db.ResourceReservations.AnyAsync(x => x.ResourceType == "SLOT" && x.ResourceId == slotId && x.ReleasedAt == null, ct) ||
        await db.ChargingSessions.AnyAsync(x => x.SlotId == slotId && x.Status == ChargingSessionStatus.Charging, ct);
    public void AddSlot(Slot slot) => db.Slots.Add(slot);

    public Task<Battery?> FindBatteryAsync(long id, CancellationToken ct) => db.Batteries.SingleOrDefaultAsync(x => x.BatteryId == id, ct);
    public async Task<(IReadOnlyList<Battery> Items, int Total)> ListBatteriesAsync(int page, int pageSize, CancellationToken ct, string? search = null, BatteryOperationalStatus? status = null)
    {
        var q = db.Batteries.AsNoTracking();
        if (!string.IsNullOrWhiteSpace(search)) { var term = search.Trim(); q = q.Where(x => x.SerialNumber.Contains(term)); }
        if (status.HasValue) q = q.Where(x => x.OperationalStatus == status.Value);
        return (await q.OrderBy(x => x.BatteryId).Skip((page - 1) * pageSize).Take(pageSize).ToListAsync(ct), await q.CountAsync(ct));
    }
    public Task<bool> BatterySerialExistsAsync(string serial, CancellationToken ct) =>
        db.Batteries.AnyAsync(x => x.SerialNumber == serial, ct);
    public async Task<bool> BatteryIsBusyAsync(long batteryId, CancellationToken ct) =>
        await db.ResourceReservations.AnyAsync(x => x.ResourceType == "BATTERY" && x.ResourceId == batteryId && x.ReleasedAt == null, ct) ||
        await db.BatteryAssignments.AnyAsync(x => x.BatteryId == batteryId && x.EndedAt == null, ct) ||
        await db.ChargingSessions.AnyAsync(x => x.BatteryId == batteryId && x.Status == ChargingSessionStatus.Charging, ct);
    public void AddBattery(Battery battery) => db.Batteries.Add(battery);
}
