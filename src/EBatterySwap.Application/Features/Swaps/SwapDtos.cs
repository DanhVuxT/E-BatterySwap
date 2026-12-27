using EBatterySwap.Domain.Entities;
using EBatterySwap.Domain.Enums;

namespace EBatterySwap.Application.Features.Swaps;

public sealed record CreateSwapRequest(long VehicleId, long StationId, IReadOnlyList<long> ReturnedBatteryIds);
public sealed record ReconcileDto(long SwapSessionId, long CommandId, string Status);
public sealed record SwapProgressDto(SwapDto Session,bool CanCancel,short? ReturnSlotNumber,short? IssueSlotNumber,string Instruction);
public sealed record SwapItemDto(long SwapItemId, byte SequenceNumber, SwapItemStatus Status,
    long? ReturnedBatteryId, long? IssuedBatteryId, long? ReturnSlotId, long? IssueSlotId,
    DateTime? ReturnedAt, DateTime? IssuedAt, string? FailureReason,
    short? ReturnSlotNumber = null, short? IssueSlotNumber = null,
    string? ReturnedSerialNumber = null, string? IssuedSerialNumber = null)
{
    public static SwapItemDto From(SwapItem x) => new(x.SwapItemId, x.SequenceNumber, x.Status,
        x.ReturnedBatteryId, x.IssuedBatteryId, x.ReturnSlotId, x.IssueSlotId,
        x.ReturnedAt, x.IssuedAt, x.FailureReason, x.ReturnSlot?.SlotNumber, x.IssueSlot?.SlotNumber,
        x.ReturnedBattery?.SerialNumber, x.IssuedBattery?.SerialNumber);
}
public sealed record SwapDto(long SwapSessionId, long VehicleId, long StationId,
    SwapSessionStatus Status, DateTime StartedAt, DateTime? EndedAt,
    string? FailureReason, IReadOnlyList<SwapItemDto> Items)
{
    public static SwapDto From(SwapSession x) => new(x.SwapSessionId, x.VehicleId, x.StationId,
        x.Status, x.StartedAt, x.EndedAt, x.FailureReason,
        x.Items.OrderBy(i => i.SequenceNumber).Select(SwapItemDto.From).ToArray());
}
