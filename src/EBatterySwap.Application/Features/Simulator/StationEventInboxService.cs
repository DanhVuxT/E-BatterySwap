using System.Text.Json;
using EBatterySwap.Application.Common.Exceptions;
using EBatterySwap.Application.Common.Policy;
using EBatterySwap.Application.Interfaces;
using EBatterySwap.Domain.Entities;
using EBatterySwap.Domain.Enums;
using Microsoft.Extensions.Options;

namespace EBatterySwap.Application.Features.Simulator;

public sealed record StationEventInput(int Version, string EventIdentifier, string EventType,
    DateTime OccurredAt, long? CommandId, long? SlotId, long? BatteryId, JsonElement? Payload);
public sealed record StationEventReceipt(string EventIdentifier, long? EventId, int Status,
    bool Replayed, string? Error);
public sealed record SlotSnapshotInput(long SlotId, string DoorStatus, string LockStatus, long? BatteryId,
    bool? Charging = null, long? ChargingFence = null);
public sealed record StationSnapshotRequest(int Version, string EventIdentifier, DateTime OccurredAt,
    IReadOnlyList<SlotSnapshotInput> Slots, long? CommandId = null);

public sealed class StationEventInboxService(IStationGatewayRepository stations, StationGatewayService identity,
    IUnitOfWork unitOfWork, TimeProvider clock, IOptions<OperationalPolicyOptions> options)
{
    private static readonly HashSet<string> AllowedTypes = new(StringComparer.Ordinal)
    {
        "HEARTBEAT", "SNAPSHOT", "COMMAND_ACCEPTED", "COMMAND_SUCCEEDED", "COMMAND_FAILED",
        "DOOR_STATE", "LOCK_STATE", "BATTERY_RETURNED", "BATTERY_ISSUED",
        "TELEMETRY_MEASURED", "CHARGING_STARTED", "CHARGING_STOPPED", "FAULT"
    };
    public async Task<IReadOnlyList<StationEventReceipt>> IngestAsync(long stationId,
        string? keyIdentifier, string? secret, IReadOnlyList<StationEventInput> inputs, CancellationToken ct)
    {
        await identity.AuthenticateAsync(stationId, keyIdentifier, secret, ct);
        if (inputs.Count is < 1 || inputs.Count > options.Value.MaximumEventBatchSize)
            throw new EBatterySwap.Application.Common.Exceptions.ValidationException(
                new Dictionary<string, string[]> { ["events"] = ["Event batch size is outside the configured limit."] });
        var receipts = new List<StationEventReceipt>(inputs.Count);
        foreach (var input in inputs)
        {
            try { receipts.Add(await IngestOneAsync(stationId, input, ct)); }
            catch (AppException ex)
            {
                unitOfWork.ClearTracking();
                receipts.Add(new StationEventReceipt(input.EventIdentifier, null, ex.StatusCode, false, ex.Message));
            }
        }
        return receipts;
    }
    private async Task<StationEventReceipt> IngestOneAsync(long stationId, StationEventInput input, CancellationToken ct)
    {
        var now = clock.GetUtcNow().UtcDateTime;
        if (input.Version != 1 || string.IsNullOrWhiteSpace(input.EventIdentifier) ||
            input.EventIdentifier.Length > 100 || !AllowedTypes.Contains(input.EventType) ||
            input.OccurredAt.Kind != DateTimeKind.Utc ||
            input.OccurredAt > now.AddSeconds(options.Value.FutureClockSkewSeconds))
            throw new EBatterySwap.Application.Common.Exceptions.ValidationException(
                new Dictionary<string, string[]> { ["event"] = ["Invalid event identifier, type, version or occurredAt."] });
        if (input.CommandId is <= 0 || input.SlotId is <= 0 || input.BatteryId is <= 0)
            throw new EBatterySwap.Application.Common.Exceptions.ValidationException(
                new Dictionary<string, string[]> { ["event"] = ["Reference identifiers must be positive."] });
        if ((input.EventType.StartsWith("COMMAND_", StringComparison.Ordinal) ||
             input.EventType is "BATTERY_RETURNED" or "BATTERY_ISSUED" or "CHARGING_STARTED" or "CHARGING_STOPPED") &&
            input.CommandId is null)
            throw new EBatterySwap.Application.Common.Exceptions.ValidationException(
                new Dictionary<string, string[]> { ["commandId"] = ["Command correlation is required."] });
        if (input.EventType is "BATTERY_RETURNED" or "BATTERY_ISSUED" or "TELEMETRY_MEASURED" or
            "CHARGING_STARTED" or "CHARGING_STOPPED" && (input.BatteryId is null || input.SlotId is null))
            throw new EBatterySwap.Application.Common.Exceptions.ValidationException(
                new Dictionary<string, string[]> { ["event"] = ["Battery and slot references are required."] });
        var payload = input.Payload?.GetRawText();
        if (payload?.Length > 8000)
            throw new EBatterySwap.Application.Common.Exceptions.ValidationException(
                new Dictionary<string, string[]> { ["payload"] = ["Payload is too large."] });
        var occurredAt = new DateTime(((input.OccurredAt.Ticks + 5_000) / 10_000) * 10_000, DateTimeKind.Utc);
        return await unitOfWork.ExecuteSerializableAsync(async transactionCt =>
        {
            var existing = await stations.FindEventAsync(stationId, input.EventIdentifier, transactionCt);
            if (existing is not null)
            {
                if (existing.EventType != input.EventType || existing.OccurredAt != occurredAt ||
                    existing.CommandId != input.CommandId || existing.SlotId != input.SlotId ||
                    existing.BatteryId != input.BatteryId || existing.Payload != payload)
                    throw new ConflictException("Event identifier was used with different content.");
                return new StationEventReceipt(input.EventIdentifier, existing.EventId,
                    existing.ProcessingStatus == EventProcessingStatus.Pending ? 202 : 200, true, null);
            }
            if (input.CommandId is long commandId &&
                (await stations.FindCommandAsync(commandId, transactionCt))?.StationId != stationId)
                throw new ConflictException("Command does not belong to this station.");
            if (input.SlotId is long slotId &&
                (await stations.FindSlotAsync(slotId, transactionCt))?.StationId != stationId)
                throw new ConflictException("Slot does not belong to this station.");
            if (input.BatteryId is long batteryId)
            {
                var battery = await stations.FindBatteryAsync(batteryId, transactionCt)
                    ?? throw new NotFoundException("Battery", batteryId);
                if (battery.CurrentSlot is not null && battery.CurrentSlot.StationId != stationId)
                    throw new ConflictException("Battery is recorded at another station.");
            }
            var stationEvent = new StationEvent { StationId = stationId,
                EventIdentifier = input.EventIdentifier, EventType = input.EventType,
                CommandId = input.CommandId, SlotId = input.SlotId, BatteryId = input.BatteryId,
                Payload = payload, OccurredAt = occurredAt, ReceivedAt = now,
                ProcessingStatus = EventProcessingStatus.Pending };
            stations.AddEvent(stationEvent);
            await unitOfWork.SaveChangesAsync(transactionCt);
            return new StationEventReceipt(input.EventIdentifier, stationEvent.EventId, 202, false, null);
        }, ct);
    }
}
