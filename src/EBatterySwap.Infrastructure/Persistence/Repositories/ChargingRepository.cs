using EBatterySwap.Application.Interfaces;
using EBatterySwap.Domain.Entities;
using EBatterySwap.Domain.Enums;
using Microsoft.EntityFrameworkCore;

namespace EBatterySwap.Infrastructure.Persistence.Repositories;

public sealed class ChargingRepository(ApplicationDbContext db) : IChargingRepository
{
    public Task<StationCommand?> FindCommandAsync(long id, CancellationToken ct) => db.StationCommands.SingleOrDefaultAsync(x => x.CommandId == id, ct);
    public Task<StationCommand?> FindPendingReconciliationAsync(string payload, CancellationToken ct) =>
        db.StationCommands.SingleOrDefaultAsync(x => x.CommandType == "REQUEST_SNAPSHOT" && x.Payload == payload &&
            (x.Status == StationCommandStatus.Pending || x.Status == StationCommandStatus.Sent || x.Status == StationCommandStatus.Acknowledged), ct);
    public Task<bool> HasOwnedReservationAsync(long ownerId, long slotId, CancellationToken ct) =>
        db.ResourceReservations.AnyAsync(x => x.OwnerType == "CHARGING" && x.OwnerId == ownerId && x.SlotId == slotId && x.ReleasedAt == null, ct);
    public Task<Battery?> FindBatteryAsync(long id, CancellationToken ct) =>
        db.Batteries.SingleOrDefaultAsync(x => x.BatteryId == id, ct);
    public Task<Slot?> FindSlotAsync(long id, CancellationToken ct) =>
        db.Slots.SingleOrDefaultAsync(x => x.SlotId == id, ct);
    public Task<Station?> FindStationAsync(long id, CancellationToken ct) =>
        db.Stations.SingleOrDefaultAsync(x => x.StationId == id, ct);
    public Task<bool> HasActiveAssignmentAsync(long batteryId, CancellationToken ct) =>
        db.BatteryAssignments.AnyAsync(x => x.BatteryId == batteryId && x.EndedAt == null, ct);
    public Task<bool> HasActiveChargeAsync(long batteryId, long slotId, CancellationToken ct) =>
        db.ChargingSessions.AnyAsync(x => (x.BatteryId == batteryId || x.SlotId == slotId) &&
            x.Status == ChargingSessionStatus.Charging, ct);
    public Task<bool> IsReservedAsync(long batteryId, long slotId, CancellationToken ct) =>
        db.ResourceReservations.AnyAsync(x => x.ReleasedAt == null &&
            ((x.ResourceType == "BATTERY" && x.ResourceId == batteryId) ||
             (x.ResourceType == "SLOT" && x.ResourceId == slotId)), ct);
    public Task<ChargingSession?> FindSessionAsync(long id, CancellationToken ct) =>
        db.ChargingSessions.SingleOrDefaultAsync(x => x.ChargingSessionId == id, ct);
    public Task<StationCommand?> FindPendingStopAsync(long sessionId, CancellationToken ct) =>
        db.StationCommands.AsNoTracking().Where(x => x.ChargingSessionId == sessionId &&
            x.CommandType == "STOP_CHARGING" && x.Status != StationCommandStatus.Failed &&
            x.Status != StationCommandStatus.Timeout && x.Status != StationCommandStatus.Cancelled)
            .OrderByDescending(x => x.CommandId).FirstOrDefaultAsync(ct);
    public async Task<(IReadOnlyList<ChargingSession> Items, int Total)> ListSessionsAsync(int page, int pageSize, CancellationToken ct)
    {
        var q = db.ChargingSessions.AsNoTracking();
        return (await q.OrderByDescending(x => x.StartedAt).ThenByDescending(x => x.ChargingSessionId)
            .Skip((page - 1) * pageSize).Take(pageSize).ToListAsync(ct), await q.CountAsync(ct));
    }
    public void AddCommand(StationCommand command) => db.StationCommands.Add(command);
    public void AddDelivery(CommandDelivery delivery) => db.CommandDeliveries.Add(delivery);
    public void AddReservation(ResourceReservation reservation) => db.ResourceReservations.Add(reservation);
}
