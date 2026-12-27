using EBatterySwap.Domain.Entities;

namespace EBatterySwap.Application.Interfaces;

public interface IAssignmentRepository
{
    Task<Vehicle?> FindVehicleWithOwnerAsync(long vehicleId, CancellationToken ct);
    Task<BatteryAssignment?> FindByIdAsync(long assignmentId, CancellationToken ct);
    Task<IReadOnlyList<Battery>> FindBatteriesAsync(IReadOnlyList<long> ids, CancellationToken ct);
    Task<int> CountActiveForVehicleAsync(long vehicleId, CancellationToken ct);
    Task<bool> HasActiveAssignmentAsync(long batteryId, CancellationToken ct);
    Task<bool> HasActiveChargeOrReservationAsync(long batteryId, CancellationToken ct);
    Task<(IReadOnlyList<BatteryAssignment> Items, int Total)> ListAsync(long? vehicleId,
        long? batteryId, bool initialOnly, int page, int pageSize, CancellationToken ct,
        EBatterySwap.Application.Features.Assignments.HandoverQueryRequest? filter = null);
    void Add(BatteryAssignment assignment);
}
