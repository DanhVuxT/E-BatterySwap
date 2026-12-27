using EBatterySwap.Application.Common.Policy;
using EBatterySwap.Domain.Entities;

namespace EBatterySwap.Application.Interfaces;

public interface ISwapRepository
{
    Task<bool> VehicleHasOpenSessionAsync(long vehicleId, CancellationToken ct);
    Task<SwapItemPlan?> FindPlanAsync(long itemId, CancellationToken ct);
    Task<SwapSession?> FindSessionAsync(long sessionId, CancellationToken ct);
    Task<(IReadOnlyList<SwapSession> Items, int Total)> ListSessionsAsync(long? ownerUserId,
        int page, int pageSize, CancellationToken ct);
    Task<bool> StationHasOpenSessionAsync(long stationId, CancellationToken ct);
    Task<IReadOnlyList<Battery>> FindReturnBatteriesAsync(IReadOnlyList<long> ids, CancellationToken ct);
    Task<bool> IsAssignedToVehicleAsync(long batteryId, long vehicleId, CancellationToken ct);
    Task<IReadOnlyList<Battery>> FindIssueBatteriesAsync(long stationId, int count,
        DateTime cutoff, OperationalPolicyOptions policy, CancellationToken ct);
    Task<IReadOnlyList<Slot>> FindEmptyReturnSlotsAsync(long stationId, int count, CancellationToken ct);
    void AddSession(SwapSession session);
    void AddItem(SwapItem item);
    void AddPlan(SwapItemPlan plan);
    void AddReservation(ResourceReservation reservation);
    void AddCommand(StationCommand command);
    void AddDelivery(CommandDelivery delivery);
    Task<IReadOnlyList<ResourceReservation>> FindActiveReservationsAsync(long sessionId, CancellationToken ct);
    Task<IReadOnlyList<StationCommand>> FindCommandsAsync(long sessionId, CancellationToken ct);
}
