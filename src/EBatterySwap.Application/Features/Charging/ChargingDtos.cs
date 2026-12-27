using EBatterySwap.Domain.Entities;
using EBatterySwap.Domain.Enums;

namespace EBatterySwap.Application.Features.Charging;

public sealed record CreateChargingRequest(long BatteryId, long SlotId);
public sealed record StopChargingRequest(string Reason);
public sealed record ChargingCommandDto(long CommandId, long BatteryId, long SlotId, string CommandType);
public sealed record ChargingSessionDto(long ChargingSessionId, long BatteryId, long SlotId,
    DateTime StartedAt, DateTime? EndedAt, decimal? StartSoc, decimal? EndSoc,
    ChargingSessionStatus Status, string? StopReason)
{
    public static ChargingSessionDto From(ChargingSession s) => new(s.ChargingSessionId, s.BatteryId,
        s.SlotId, s.StartedAt, s.EndedAt, s.StartSoc, s.EndSoc, s.Status, s.StopReason);
}
