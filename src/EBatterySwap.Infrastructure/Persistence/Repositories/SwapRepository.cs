using EBatterySwap.Application.Common.Policy;
using EBatterySwap.Application.Interfaces;
using EBatterySwap.Domain.Entities;
using EBatterySwap.Domain.Enums;
using Microsoft.EntityFrameworkCore;

namespace EBatterySwap.Infrastructure.Persistence.Repositories;

public sealed class SwapRepository(ApplicationDbContext db) : ISwapRepository
{
    public Task<bool> VehicleHasOpenSessionAsync(long vehicleId, CancellationToken ct) =>
        db.SwapSessions.AnyAsync(x => x.VehicleId == vehicleId && x.EndedAt == null, ct);
    public Task<SwapItemPlan?> FindPlanAsync(long itemId,CancellationToken ct)=>
        db.SwapItemPlans.AsNoTracking().SingleOrDefaultAsync(x=>x.SwapItemId==itemId,ct);
    public Task<SwapSession?> FindSessionAsync(long id, CancellationToken ct) =>
        db.SwapSessions.Include(x => x.Vehicle)
            .Include(x => x.Items).ThenInclude(x => x.ReturnSlot)
            .Include(x => x.Items).ThenInclude(x => x.IssueSlot)
            .Include(x => x.Items).ThenInclude(x => x.ReturnedBattery)
            .Include(x => x.Items).ThenInclude(x => x.IssuedBattery)
            .SingleOrDefaultAsync(x => x.SwapSessionId == id, ct);
    public async Task<(IReadOnlyList<SwapSession> Items, int Total)> ListSessionsAsync(long? ownerUserId,
        int page, int pageSize, CancellationToken ct)
    {
        var q = db.SwapSessions.AsNoTracking().AsQueryable();
        if (ownerUserId.HasValue) q = q.Where(x => x.Vehicle.UserId == ownerUserId.Value);
        return (await q.OrderByDescending(x => x.StartedAt).ThenByDescending(x => x.SwapSessionId)
            .Skip((page - 1) * pageSize).Take(pageSize)
            .Include(x => x.Items).ThenInclude(x => x.ReturnSlot)
            .Include(x => x.Items).ThenInclude(x => x.IssueSlot)
            .Include(x => x.Items).ThenInclude(x => x.ReturnedBattery)
            .Include(x => x.Items).ThenInclude(x => x.IssuedBattery)
            .ToListAsync(ct), await q.CountAsync(ct));
    }
    public Task<bool> StationHasOpenSessionAsync(long stationId, CancellationToken ct) =>
        db.SwapSessions.AnyAsync(x => x.StationId == stationId && x.EndedAt == null, ct);
    public async Task<IReadOnlyList<Battery>> FindReturnBatteriesAsync(IReadOnlyList<long> ids, CancellationToken ct) =>
        await db.Batteries.Where(x => ids.Contains(x.BatteryId)).OrderBy(x => x.BatteryId).ToListAsync(ct);
    public Task<bool> IsAssignedToVehicleAsync(long batteryId, long vehicleId, CancellationToken ct) =>
        db.BatteryAssignments.AnyAsync(x => x.BatteryId == batteryId && x.VehicleId == vehicleId && x.EndedAt == null, ct);
    public async Task<IReadOnlyList<Battery>> FindIssueBatteriesAsync(long stationId, int count,
        DateTime cutoff, OperationalPolicyOptions policy, CancellationToken ct) =>
        await db.Batteries.Include(x => x.CurrentSlot)
            .Where(b => b.LocationType == BatteryLocationType.Slot && b.CurrentSlotId != null &&
                b.CurrentSlot!.StationId == stationId && b.CurrentSlot.OperationalStatus == SlotOperationalStatus.Available &&
                b.CurrentSlot.DoorStatus == SlotDoorStatus.Closed && b.CurrentSlot.LockStatus == SlotLockStatus.Locked &&
                b.OperationalStatus == BatteryOperationalStatus.Normal &&
                b.Soc >= policy.MinimumIssueSoc && b.Soh >= policy.MinimumIssueSoh &&
                b.Temperature >= policy.MinimumTemperature && b.Temperature <= policy.MaximumTemperature &&
                b.LastTelemetryAt >= cutoff &&
                !db.BatteryAssignments.Any(a => a.BatteryId == b.BatteryId && a.EndedAt == null) &&
                !db.ChargingSessions.Any(c => c.BatteryId == b.BatteryId && c.Status == ChargingSessionStatus.Charging) &&
                !db.ResourceReservations.Any(r => r.ReleasedAt == null &&
                    ((r.ResourceType == "BATTERY" && r.ResourceId == b.BatteryId) ||
                     (r.ResourceType == "SLOT" && r.ResourceId == b.CurrentSlotId))))
            .OrderByDescending(x => x.Soc).ThenBy(x => x.BatteryId).Take(count).ToListAsync(ct);
    public async Task<IReadOnlyList<Slot>> FindEmptyReturnSlotsAsync(long stationId, int count, CancellationToken ct) =>
        await db.Slots.Where(s => s.StationId == stationId && s.OperationalStatus == SlotOperationalStatus.Available &&
            s.DoorStatus == SlotDoorStatus.Closed && s.LockStatus == SlotLockStatus.Locked &&
            !db.Batteries.Any(b => b.CurrentSlotId == s.SlotId) &&
            !db.ResourceReservations.Any(r => r.ResourceType == "SLOT" && r.ResourceId == s.SlotId && r.ReleasedAt == null) &&
            !db.ChargingSessions.Any(c => c.SlotId == s.SlotId && c.Status == ChargingSessionStatus.Charging))
            .OrderBy(s => s.SlotNumber).Take(count).ToListAsync(ct);
    public void AddSession(SwapSession session) => db.SwapSessions.Add(session);
    public void AddItem(SwapItem item) => db.SwapItems.Add(item);
    public void AddPlan(SwapItemPlan plan) => db.SwapItemPlans.Add(plan);
    public void AddReservation(ResourceReservation reservation) => db.ResourceReservations.Add(reservation);
    public void AddCommand(StationCommand command) => db.StationCommands.Add(command);
    public void AddDelivery(CommandDelivery delivery) => db.CommandDeliveries.Add(delivery);
    public async Task<IReadOnlyList<ResourceReservation>> FindActiveReservationsAsync(long sessionId, CancellationToken ct) =>
        await db.ResourceReservations.Where(x => x.OwnerType == "SWAP" && x.OwnerId == sessionId && x.ReleasedAt == null).ToListAsync(ct);
    public async Task<IReadOnlyList<StationCommand>> FindCommandsAsync(long sessionId, CancellationToken ct) =>
        await db.StationCommands.Where(x => x.SwapItemId != null && db.SwapItems.Any(i => i.SwapItemId == x.SwapItemId && i.SwapSessionId == sessionId))
            .ToListAsync(ct);
}
