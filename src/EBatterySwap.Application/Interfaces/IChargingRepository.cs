using EBatterySwap.Domain.Entities;

namespace EBatterySwap.Application.Interfaces;

public interface IChargingRepository
{
    Task<StationCommand?> FindCommandAsync(long id, CancellationToken ct);
    Task<StationCommand?> FindPendingReconciliationAsync(string payload, CancellationToken ct);
    Task<bool> HasOwnedReservationAsync(long ownerId, long slotId, CancellationToken ct);
    Task<Battery?> FindBatteryAsync(long id, CancellationToken ct);
    Task<Slot?> FindSlotAsync(long id, CancellationToken ct);
    Task<Station?> FindStationAsync(long id, CancellationToken ct);
    Task<bool> HasActiveAssignmentAsync(long batteryId, CancellationToken ct);
    Task<bool> HasActiveChargeAsync(long batteryId, long slotId, CancellationToken ct);
    Task<bool> IsReservedAsync(long batteryId, long slotId, CancellationToken ct);
    Task<ChargingSession?> FindSessionAsync(long id, CancellationToken ct);
    Task<StationCommand?> FindPendingStopAsync(long sessionId, CancellationToken ct);
    Task<(IReadOnlyList<ChargingSession> Items, int Total)> ListSessionsAsync(int page, int pageSize, CancellationToken ct);
    void AddCommand(StationCommand command);
    void AddDelivery(CommandDelivery delivery);
    void AddReservation(ResourceReservation reservation);
}
