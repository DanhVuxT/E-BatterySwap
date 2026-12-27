using EBatterySwap.Domain.Entities;
using EBatterySwap.Domain.Enums;

namespace EBatterySwap.Application.Features.Assignments;

public sealed record AssignmentDto(long AssignmentId, long BatteryId, long VehicleId,
    DateTime AssignedAt, DateTime? EndedAt, AssignmentSource Source, long? RecordedByUserId,
    string? SerialNumber = null)
{
    public static AssignmentDto From(BatteryAssignment a) => new(a.AssignmentId, a.BatteryId,
        a.VehicleId, a.AssignedAt, a.EndedAt, a.AssignmentSource, a.RecordedByUserId, a.Battery?.SerialNumber);
}
public sealed record CreateHandoverRequest(long VehicleId, IReadOnlyList<long> BatteryIds);
public sealed record HandoverDto(long VehicleId, DateTime HandedOverAt,
    long RecordedByUserId, IReadOnlyList<AssignmentDto> Assignments);
public sealed record ReturnToStorageRequest(string Reason);
