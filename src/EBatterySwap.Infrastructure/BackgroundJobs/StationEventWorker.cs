using System.Text.Json;
using EBatterySwap.Domain.Entities;
using EBatterySwap.Domain.Enums;
using EBatterySwap.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using EBatterySwap.Application.Common.Policy;
using EBatterySwap.Application.Features.Simulator;
using Microsoft.Extensions.Options;

namespace EBatterySwap.Infrastructure.BackgroundJobs;

public sealed class StationEventWorker(IServiceScopeFactory scopes, ILogger<StationEventWorker> logger)
    : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                using var scope = scopes.CreateScope();
                var processor = scope.ServiceProvider.GetRequiredService<StationEventProcessor>();
                if (await processor.ProcessOneAsync(stoppingToken)) continue;
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested) { break; }
            catch (Exception ex) { logger.LogError(ex, "Station event processing iteration failed."); }
            try { await Task.Delay(TimeSpan.FromSeconds(1), stoppingToken); }
            catch (OperationCanceledException) { break; }
        }
    }
}

public sealed partial class StationEventProcessor(ApplicationDbContext db, TimeProvider clock, IOptions<OperationalPolicyOptions> policyOptions)
{
    private sealed record TelemetryPayload(int Version, decimal Soc, decimal? Soh, decimal? Temperature);
    private sealed record StatePayload(int Version, string Status);
    private sealed record SnapshotPayload(int Version, IReadOnlyList<SlotSnapshotInput> Slots);
    private sealed record FaultPayload(int Version, string Code);
    private sealed record ChargingStopPayload(int Version, long BatteryId, string? Reason, string? Outcome);

    public Task<bool> ProcessOneAsync(CancellationToken ct) =>
        db.Database.CreateExecutionStrategy().ExecuteAsync(async () =>
        {
            db.ChangeTracker.Clear();
            await using var transaction = await db.Database.BeginTransactionAsync(System.Data.IsolationLevel.ReadCommitted, ct);
            var candidates = await db.StationEvents.FromSqlRaw("""
                SELECT TOP (1) * FROM dbo.StationEvent WITH (UPDLOCK, READPAST, ROWLOCK)
                WHERE ProcessingStatus = 'PENDING' AND EventType IN
                  ('HEARTBEAT','COMMAND_ACCEPTED','COMMAND_SUCCEEDED','COMMAND_FAILED',
                   'DOOR_STATE','LOCK_STATE','TELEMETRY_MEASURED','BATTERY_RETURNED','BATTERY_ISSUED',
                   'CHARGING_STARTED','CHARGING_STOPPED','SNAPSHOT','FAULT')
                ORDER BY EventId
                """).ToListAsync(ct);
            var stationEvent = candidates.SingleOrDefault();
            if (stationEvent is null)
            {
                await transaction.CommitAsync(ct);
                return false;
            }
            var now = clock.GetUtcNow().UtcDateTime;
            await transaction.CreateSavepointAsync("BeforeApply", ct);
            try
            {
                await ApplyAsync(stationEvent, now, ct);
                stationEvent.ProcessingStatus = EventProcessingStatus.Processed;
                stationEvent.ProcessedAt = now;
            }
            catch (Exception ex) when (ex is InvalidOperationException or JsonException or ArgumentException)
            {
                var eventId = stationEvent.EventId;
                await transaction.RollbackToSavepointAsync("BeforeApply", ct);
                db.ChangeTracker.Clear();
                stationEvent = await db.StationEvents.SingleAsync(x => x.EventId == eventId, ct);
                stationEvent.ProcessingStatus = EventProcessingStatus.Failed;
                stationEvent.ProcessedAt = now;
                stationEvent.ProcessingError = "Event content or workflow state is invalid.";
                db.Alerts.Add(new Alert { StationId = stationEvent.StationId, EventId = stationEvent.EventId,
                    EpisodeKey = $"EVENT:{stationEvent.EventId}", AlertType = "EventProcessingFault",
                    Severity = AlertSeverity.Warning, Title = "Station event requires review",
                    Description = "Event content or workflow state is invalid.",
                    Status = AlertStatus.Open, CreatedAt = now });
            }
            await db.SaveChangesAsync(ct);
            await transaction.CommitAsync(ct);
            return true;
        });

    private async Task ApplyAsync(StationEvent e, DateTime now, CancellationToken ct)
    {
        switch (e.EventType)
        {
            case "HEARTBEAT":
            {
                var station = await db.Stations.SingleAsync(x => x.StationId == e.StationId, ct);
                if (station.LastSeenAt is null || station.LastSeenAt < e.ReceivedAt) station.LastSeenAt = e.ReceivedAt;
                station.ConnectionStatus = StationConnectionStatus.Online;
                break;
            }
            case "COMMAND_ACCEPTED":
            case "COMMAND_SUCCEEDED":
            case "COMMAND_FAILED":
            {
                if (e.CommandId is null) throw new InvalidOperationException();
                var command = await db.StationCommands.SingleAsync(x => x.CommandId == e.CommandId, ct);
                if (command.StationId != e.StationId) throw new InvalidOperationException();
                if (e.EventType == "COMMAND_ACCEPTED")
                {
                    if (command.Status != StationCommandStatus.Sent) throw new InvalidOperationException();
                    command.Status = StationCommandStatus.Acknowledged;
                }
                else
                {
                    // A correlated snapshot can already complete REQUEST_SNAPSHOT before
                    // the device's success receipt arrives. Repeated outcome evidence is a no-op.
                    if ((e.EventType == "COMMAND_SUCCEEDED" && command.Status == StationCommandStatus.Succeeded) ||
                        (e.EventType == "COMMAND_FAILED" && command.Status == StationCommandStatus.Failed)) break;
                    if (command.Status is not (StationCommandStatus.Sent or StationCommandStatus.Acknowledged))
                        throw new InvalidOperationException();
                    command.Status = e.EventType == "COMMAND_SUCCEEDED"
                        ? StationCommandStatus.Succeeded : StationCommandStatus.Failed;
                    command.CompletedAt = now;
                    if (e.EventType == "COMMAND_FAILED" && command.SwapItemId is long failedItemId)
                    {
                        var failedItem=await db.SwapItems.SingleAsync(x=>x.SwapItemId==failedItemId,ct);
                        var failedSession=await db.SwapSessions.SingleAsync(x=>x.SwapSessionId==failedItem.SwapSessionId,ct);
                        if(failedSession.EndedAt is null)
                        {
                            failedSession.FailureReason="Command failed; physical state requires reconciliation.";
                            await AddSwapReconciliationAlertAsync(e,failedSession,now,ct);
                        }
                    }
                    if (e.EventType == "COMMAND_SUCCEEDED" && command.SwapItemId is long swapItemId)
                        await TryAdvanceSwapAsync(swapItemId, now, ct);
                }
                break;
            }
            case "DOOR_STATE":
            case "LOCK_STATE":
            {
                if (e.SlotId is null) throw new InvalidOperationException();
                var slot = await db.Slots.SingleAsync(x => x.SlotId == e.SlotId, ct);
                if (slot.StationId != e.StationId) throw new InvalidOperationException();
                var payload = JsonSerializer.Deserialize<StatePayload>(e.Payload ?? "", new JsonSerializerOptions(JsonSerializerDefaults.Web))
                    ?? throw new InvalidOperationException();
                if (payload.Version != 1) throw new InvalidOperationException();
                if (e.EventType == "DOOR_STATE")
                {
                    if (!Enum.TryParse<SlotDoorStatus>(payload.Status, true, out var door) || !Enum.IsDefined(door))
                        throw new InvalidOperationException();
                    slot.DoorStatus = door;
                }
                else
                {
                    if (!Enum.TryParse<SlotLockStatus>(payload.Status, true, out var locked) || !Enum.IsDefined(locked))
                        throw new InvalidOperationException();
                    slot.LockStatus = locked;
                }
                var matchingItems = await db.SwapItems.Where(x =>
                    (x.ReturnSlotId == slot.SlotId && x.Status == SwapItemStatus.ReturnConfirmed) ||
                    (x.IssueSlotId == slot.SlotId && x.Status == SwapItemStatus.IssueConfirmed))
                    .Select(x => x.SwapItemId).ToListAsync(ct);
                foreach (var itemId in matchingItems) await TryAdvanceSwapAsync(itemId, now, ct);
                break;
            }
            case "TELEMETRY_MEASURED":
            {
                if (e.BatteryId is null || e.SlotId is null) throw new InvalidOperationException();
                var battery = await db.Batteries.SingleAsync(x => x.BatteryId == e.BatteryId, ct);
                var slot = await db.Slots.SingleAsync(x => x.SlotId == e.SlotId, ct);
                if (battery.CurrentSlotId != slot.SlotId || slot.StationId != e.StationId)
                    throw new InvalidOperationException();
                var payload = JsonSerializer.Deserialize<TelemetryPayload>(e.Payload ?? "", new JsonSerializerOptions(JsonSerializerDefaults.Web))
                    ?? throw new InvalidOperationException();
                if (payload.Version != 1 || payload.Soc is < 0 or > 100 ||
                    payload.Soh is < 0 or > 100 || payload.Temperature is < -100 or > 150)
                    throw new InvalidOperationException();
                db.BatteryTelemetries.Add(new BatteryTelemetry { BatteryId = battery.BatteryId,
                    Soc = payload.Soc, Soh = payload.Soh, Temperature = payload.Temperature,
                    MeasuredAt = e.OccurredAt, ReceivedAt = e.ReceivedAt, Source = TelemetrySource.Simulator });
                var currentMeasurement = battery.LastTelemetryAt is null || e.OccurredAt > battery.LastTelemetryAt;
                if (currentMeasurement)
                {
                    battery.Soc = payload.Soc; battery.Soh = payload.Soh;
                    battery.Temperature = payload.Temperature; battery.LastTelemetryAt = e.OccurredAt;
                }
                var waitingItems = await db.SwapItemPlans.Where(x => x.PlannedIssueSlotId == slot.SlotId)
                    .Join(db.SwapItems.Where(x => x.Status == SwapItemStatus.ReturnConfirmed),
                        p => p.SwapItemId, i => i.SwapItemId, (p, i) => i.SwapItemId).ToListAsync(ct);
                foreach (var itemId in waitingItems) await TryAdvanceSwapAsync(itemId, now, ct);
                var activeCharge = await db.ChargingSessions.SingleOrDefaultAsync(x =>
                    x.BatteryId == battery.BatteryId && x.Status == ChargingSessionStatus.Charging, ct);
                if (currentMeasurement && activeCharge is not null &&
                    (payload.Soc >= 100 || payload.Temperature > policyOptions.Value.MaximumTemperature) &&
                    !await db.StationCommands.AnyAsync(x => x.ChargingSessionId == activeCharge.ChargingSessionId &&
                        x.CommandType == "STOP_CHARGING" && x.Status != StationCommandStatus.Failed &&
                        x.Status != StationCommandStatus.Timeout && x.Status != StationCommandStatus.Cancelled, ct))
                    await QueueStopChargingAsync(activeCharge, slot.StationId,
                        payload.Soc >= 100 ? "SOC full" : "Over temperature", now, ct);
                break;
            }
            case "BATTERY_RETURNED":
                await ConfirmReturnedAsync(e, now, ct);
                break;
            case "BATTERY_ISSUED":
                await ConfirmIssuedAsync(e, now, ct);
                break;
            case "CHARGING_STARTED":
                await ConfirmChargingStartedAsync(e, ct);
                break;
            case "CHARGING_STOPPED":
                await ConfirmChargingStoppedAsync(e, ct);
                break;
            case "SNAPSHOT":
            {
                var snapshot = JsonSerializer.Deserialize<SnapshotPayload>(e.Payload ?? "",
                    new JsonSerializerOptions(JsonSerializerDefaults.Web)) ?? throw new InvalidOperationException();
                if (snapshot.Version != 1 || snapshot.Slots is null || snapshot.Slots.Count is < 1 or > 100)
                    throw new InvalidOperationException();
                var mismatch = false;
                foreach (var reported in snapshot.Slots)
                {
                    var slot = await db.Slots.SingleOrDefaultAsync(x => x.SlotId == reported.SlotId, ct);
                    if (slot is null || slot.StationId != e.StationId) throw new InvalidOperationException();
                    var recordedBattery = await db.Batteries.Where(x => x.CurrentSlotId == slot.SlotId)
                        .Select(x => (long?)x.BatteryId).SingleOrDefaultAsync(ct);
                    if (!string.Equals(slot.DoorStatus.ToString(), reported.DoorStatus, StringComparison.OrdinalIgnoreCase) ||
                        !string.Equals(slot.LockStatus.ToString(), reported.LockStatus, StringComparison.OrdinalIgnoreCase) ||
                        recordedBattery != reported.BatteryId)
                    {
                        mismatch = true;
                        var episode = $"SNAPSHOT_MISMATCH:{e.StationId}:{slot.SlotId}";
                        if (!await db.Alerts.AnyAsync(x => x.StationId == e.StationId && x.EpisodeKey == episode &&
                            x.Status != AlertStatus.Resolved, ct))
                            db.Alerts.Add(new Alert { StationId = e.StationId, EventId = e.EventId,
                                EpisodeKey = episode, AlertType = "SwapNeedsReconciliation",
                                Severity = AlertSeverity.Warning, Title = "Snapshot differs from recorded state",
                                Description = "Review physical slot state; database was not changed by snapshot.",
                                Status = AlertStatus.Open, CreatedAt = now });
                    }
                }
                if (!mismatch && e.CommandId is long snapshotCommandId)
                    await ApplyCorrelatedSnapshotAsync(e, snapshotCommandId, snapshot, now, ct);
                break;
            }
            case "FAULT":
            {
                var fault = JsonSerializer.Deserialize<FaultPayload>(e.Payload ?? "",
                    new JsonSerializerOptions(JsonSerializerDefaults.Web)) ?? throw new InvalidOperationException();
                if (fault.Version != 1 || fault.Code is not ("DOOR_FAULT" or "LOCK_FAULT" or
                    "CHARGING_FAULT" or "OVER_TEMPERATURE" or "INVALID_BATTERY_RETURN"))
                    throw new InvalidOperationException();
                var alertType = fault.Code switch
                {
                    "DOOR_FAULT" => "DoorFault", "LOCK_FAULT" => "LockFault",
                    "CHARGING_FAULT" => "ChargingFault", "OVER_TEMPERATURE" => "OverTemperature",
                    _ => "InvalidBatteryReturn"
                };
                var episode = $"FAULT:{e.StationId}:{e.SlotId}:{fault.Code}";
                if (e.SlotId is long chargingSlotId && fault.Code is
                    ("DOOR_FAULT" or "LOCK_FAULT" or "CHARGING_FAULT" or "OVER_TEMPERATURE"))
                {
                    var activeCharge = await db.ChargingSessions.SingleOrDefaultAsync(x =>
                        x.SlotId == chargingSlotId && x.Status == ChargingSessionStatus.Charging, ct);
                    if (activeCharge is not null && !await db.StationCommands.AnyAsync(x =>
                        x.ChargingSessionId == activeCharge.ChargingSessionId && x.CommandType == "STOP_CHARGING" &&
                        x.Status != StationCommandStatus.Failed && x.Status != StationCommandStatus.Timeout &&
                        x.Status != StationCommandStatus.Cancelled, ct))
                        await QueueStopChargingAsync(activeCharge, e.StationId, $"Station fault: {fault.Code}", now, ct);
                }
                // A successful unlock does not prove the door or transfer succeeded.
                // Preserve physical evidence and reservations until reconciliation.
                if (e.CommandId is long faultCommandId)
                {
                    var faultCommand = await db.StationCommands.SingleAsync(x => x.CommandId == faultCommandId, ct);
                    if (faultCommand.SwapItemId is long faultItemId)
                    {
                        var faultItem = await db.SwapItems.SingleAsync(x => x.SwapItemId == faultItemId, ct);
                        var faultSession = await db.SwapSessions.SingleAsync(x => x.SwapSessionId == faultItem.SwapSessionId, ct);
                        if (faultSession.EndedAt is null && faultItem.Status is not
                            (SwapItemStatus.Completed or SwapItemStatus.Failed or SwapItemStatus.Cancelled))
                        {
                            faultSession.FailureReason = "Station fault; physical state requires reconciliation.";
                            await AddSwapReconciliationAlertAsync(e, faultSession, now, ct);
                        }
                    }
                }
                if (!await db.Alerts.AnyAsync(x => x.StationId == e.StationId && x.EpisodeKey == episode &&
                    x.Status != AlertStatus.Resolved, ct))
                    db.Alerts.Add(new Alert { StationId = e.StationId, EventId = e.EventId,
                        EpisodeKey = episode, AlertType = alertType,
                        Severity = AlertSeverity.Warning, Title = "Station reported a fault",
                        Description = "Inspect the station event and hardware state.",
                        Status = AlertStatus.Open, CreatedAt = now });
                break;
            }
            default: throw new InvalidOperationException();
        }
    }
    private async Task ApplyCorrelatedSnapshotAsync(StationEvent e, long commandId,
        SnapshotPayload snapshot, DateTime now, CancellationToken ct)
    {
        var command = await db.StationCommands.SingleOrDefaultAsync(x => x.CommandId == commandId, ct);
        if (command is null || command.StationId != e.StationId || command.CommandType != "REQUEST_SNAPSHOT")
            throw new InvalidOperationException();
        using var requestBody = JsonDocument.Parse(command.Payload ?? "{}");
        if (requestBody.RootElement.TryGetProperty("chargingCommandId", out var sourceId))
        {
            await ReconcileChargingSnapshotAsync(e, command, sourceId.GetInt64(), snapshot, now, ct);
            return;
        }
        if (command.SwapItemId is null) throw new InvalidOperationException();
        // A consumed request cannot authorize recovery from a later fault.
        if (command.Status is not (StationCommandStatus.Sent or StationCommandStatus.Acknowledged) ||
            e.OccurredAt < command.CreatedAt) return;
        var item = await db.SwapItems.SingleAsync(x => x.SwapItemId == command.SwapItemId, ct);
        if (item.Status is SwapItemStatus.Completed or SwapItemStatus.Failed or SwapItemStatus.Cancelled) return;
        var plan = await db.SwapItemPlans.SingleAsync(x => x.SwapItemId == item.SwapItemId, ct);
        var session = await db.SwapSessions.SingleAsync(x => x.SwapSessionId == item.SwapSessionId, ct);
        if (session.EndedAt is not null) return;
        var returnEvidence = snapshot.Slots.SingleOrDefault(x => x.SlotId == plan.PlannedReturnSlotId);
        var issueEvidence = snapshot.Slots.SingleOrDefault(x => x.SlotId == plan.PlannedIssueSlotId);
        if (returnEvidence is null || issueEvidence is null) return;
        command.Status = StationCommandStatus.Succeeded;
        command.CompletedAt = now;
        if (session.FailureReason is null) return;
        if (item.Status == SwapItemStatus.Pending)
        {
            var returned = await db.Batteries.SingleAsync(x => x.BatteryId == plan.ExpectedReturnedBatteryId, ct);
            var issue = await db.Batteries.SingleAsync(x => x.BatteryId == plan.PlannedIssuedBatteryId, ct);
            if (returnEvidence.DoorStatus.Equals("CLOSED", StringComparison.OrdinalIgnoreCase) &&
                returnEvidence.LockStatus.Equals("LOCKED", StringComparison.OrdinalIgnoreCase) &&
                returnEvidence.BatteryId is null &&
                issueEvidence.DoorStatus.Equals("CLOSED", StringComparison.OrdinalIgnoreCase) &&
                issueEvidence.LockStatus.Equals("LOCKED", StringComparison.OrdinalIgnoreCase) &&
                issueEvidence.BatteryId == issue.BatteryId &&
                returned.LocationType == BatteryLocationType.Vehicle && returned.CurrentSlotId is null &&
                issue.LocationType == BatteryLocationType.Slot && issue.CurrentSlotId == plan.PlannedIssueSlotId)
            {
                item.Status = SwapItemStatus.Failed;
                item.FailureReason = "Command failed before physical battery movement; snapshot confirmed.";
                foreach (var remaining in await db.SwapItems.Where(x => x.SwapSessionId == session.SwapSessionId &&
                    x.SequenceNumber > item.SequenceNumber && x.Status == SwapItemStatus.Pending).ToListAsync(ct))
                    remaining.Status = SwapItemStatus.Cancelled;
                var completed = await db.SwapItems.AnyAsync(x => x.SwapSessionId == session.SwapSessionId &&
                    x.Status == SwapItemStatus.Completed, ct);
                session.Status = completed ? SwapSessionStatus.PartiallyCompleted : SwapSessionStatus.Failed;
                session.EndedAt = now;
                session.FailureReason = "Snapshot confirmed no movement for unfinished item.";
                foreach (var reservation in await db.ResourceReservations.Where(x => x.OwnerType == "SWAP" &&
                    x.OwnerId == session.SwapSessionId && x.ReleasedAt == null).ToListAsync(ct))
                { reservation.ReleasedAt = now; reservation.ReleaseReason = "Snapshot confirmed terminal state"; }
            }
        }
        else if (item.Status is SwapItemStatus.ReturnConfirmed or SwapItemStatus.IssueConfirmed)
        {
            session.FailureReason = null;
            await TryAdvanceSwapAsync(item.SwapItemId, now, ct);
        }
    }

    private async Task QueueStopChargingAsync(ChargingSession session, long stationId,
        string reason, DateTime now, CancellationToken ct)
    {
        var outcome = reason is "Over temperature" or "Station fault: OVER_TEMPERATURE" or "Station fault: CHARGING_FAULT"
            ? "Failed" : reason is "Station fault: DOOR_FAULT" or "Station fault: LOCK_FAULT" or "Reconciled charging; safe stop requested" ? "Interrupted" : "Completed";
        var command = new StationCommand { StationId = stationId, SlotId = session.SlotId,
            ChargingSessionId = session.ChargingSessionId, CommandType = "STOP_CHARGING",
            Payload = JsonSerializer.Serialize(new { version = 1, batteryId = session.BatteryId, reason, outcome }),
            Status = StationCommandStatus.Pending, CreatedAt = now };
        db.StationCommands.Add(command); await db.SaveChangesAsync(ct);
        db.CommandDeliveries.Add(new CommandDelivery { CommandId = command.CommandId,
            DeadlineAt = now.AddSeconds(policyOptions.Value.CommandTimeoutSeconds *
                (policyOptions.Value.MaximumCommandRedeliveries + 1)) });
        if (reason == "Over temperature")
            db.Alerts.Add(new Alert { StationId = stationId, EventId = null,
                EpisodeKey = $"OVER_TEMP:{session.ChargingSessionId}", AlertType = "OverTemperature",
                Severity = AlertSeverity.Error, Title = "Charging battery is too hot",
                Description = "Stop requested; await physical confirmation.",
                Status = AlertStatus.Open, CreatedAt = now });
    }
    private async Task ConfirmChargingStartedAsync(StationEvent e, CancellationToken ct)
    {
        if (e.CommandId is null || e.BatteryId is null || e.SlotId is null) throw new InvalidOperationException();
        var command = await db.StationCommands.SingleAsync(x => x.CommandId == e.CommandId, ct);
        var slot = await db.Slots.SingleAsync(x => x.SlotId == e.SlotId, ct);
        var battery = await db.Batteries.SingleAsync(x => x.BatteryId == e.BatteryId, ct);
        if (command.CommandType != "START_CHARGING" || command.StationId != e.StationId ||
            command.SlotId != slot.SlotId || slot.StationId != e.StationId ||
            command.Status is not (StationCommandStatus.Sent or StationCommandStatus.Acknowledged or StationCommandStatus.Succeeded) ||
            battery.CurrentSlotId != slot.SlotId || battery.LocationType != BatteryLocationType.Slot ||
            await db.ChargingSessions.AnyAsync(x => x.BatteryId == battery.BatteryId && x.Status == ChargingSessionStatus.Charging &&
                x.ChargingSessionId != command.ChargingSessionId, ct))
            throw new InvalidOperationException();
        if (command.ChargingSessionId is long confirmedSessionId)
        {
            var confirmed = await db.ChargingSessions.SingleAsync(x => x.ChargingSessionId == confirmedSessionId, ct);
            if (confirmed.BatteryId != e.BatteryId || confirmed.SlotId != e.SlotId) throw new InvalidOperationException();
            return;
        }
        var reservations = await db.ResourceReservations.Where(x => x.OwnerType == "CHARGING" &&
            x.OwnerId == command.CommandId && x.ReleasedAt == null &&
            ((x.ResourceType == "BATTERY" && x.ResourceId == battery.BatteryId) ||
             (x.ResourceType == "SLOT" && x.ResourceId == slot.SlotId))).ToListAsync(ct);
        if (reservations.Count != 2) throw new InvalidOperationException();
        var session = new ChargingSession { BatteryId = battery.BatteryId, SlotId = slot.SlotId,
            StartedAt = e.OccurredAt, StartSoc = battery.Soc, Status = ChargingSessionStatus.Charging };
        db.ChargingSessions.Add(session); await db.SaveChangesAsync(ct);
        command.ChargingSessionId = session.ChargingSessionId;
        foreach (var reservation in reservations) reservation.OwnerId = session.ChargingSessionId;
    }
    private async Task ConfirmChargingStoppedAsync(StationEvent e, CancellationToken ct)
    {
        if (e.CommandId is null || e.BatteryId is null || e.SlotId is null) throw new InvalidOperationException();
        var command = await db.StationCommands.SingleAsync(x => x.CommandId == e.CommandId, ct);
        if (command.CommandType != "STOP_CHARGING" || command.StationId != e.StationId ||
            command.SlotId != e.SlotId || command.ChargingSessionId is null ||
            command.Status is not (StationCommandStatus.Sent or StationCommandStatus.Acknowledged or
                StationCommandStatus.Succeeded or StationCommandStatus.Timeout))
            throw new InvalidOperationException();
        var session = await db.ChargingSessions.SingleAsync(x => x.ChargingSessionId == command.ChargingSessionId, ct);
        if (session.Status != ChargingSessionStatus.Charging || session.BatteryId != e.BatteryId ||
            session.SlotId != e.SlotId || e.OccurredAt < session.StartedAt) throw new InvalidOperationException();
        var battery = await db.Batteries.SingleAsync(x => x.BatteryId == session.BatteryId, ct);
        var stop = JsonSerializer.Deserialize<ChargingStopPayload>(command.Payload ?? "",
            new JsonSerializerOptions(JsonSerializerDefaults.Web));
        var reason = stop?.Reason ?? "Confirmed by station";
        // The outcome is set by the server's safety policy, never by an arbitrary device payload.
        var outcome = stop?.Outcome ?? (reason == "Over temperature" ? "Failed" : "Completed");
        session.Status = outcome switch
        {
            "Completed" => ChargingSessionStatus.Completed,
            "Interrupted" => ChargingSessionStatus.Interrupted,
            "Failed" => ChargingSessionStatus.Failed,
            _ => throw new InvalidOperationException()
        };
        session.EndedAt = e.OccurredAt;
        session.EndSoc = battery.Soc; session.StopReason = reason;
        foreach (var reservation in await db.ResourceReservations.Where(x => x.OwnerType == "CHARGING" &&
            x.OwnerId == session.ChargingSessionId && x.ReleasedAt == null &&
            ((x.ResourceType == "BATTERY" && x.ResourceId == session.BatteryId) ||
             (x.ResourceType == "SLOT" && x.ResourceId == session.SlotId))).ToListAsync(ct))
        { reservation.ReleasedAt = e.ReceivedAt; reservation.ReleaseReason = "Charging stopped"; }
    }

    private async Task<(SwapItem Item, SwapItemPlan Plan, SwapSession Session, StationCommand Command)>
        CorrelatedSwapAsync(StationEvent e, string expectedStep, CancellationToken ct)
    {
        if (e.CommandId is null || e.SlotId is null || e.BatteryId is null) throw new InvalidOperationException();
        var command = await db.StationCommands.SingleAsync(x => x.CommandId == e.CommandId, ct);
        if (command.StationId != e.StationId || command.SlotId != e.SlotId ||
            command.CommandType != "UNLOCK_DOOR" || command.SwapItemId is null ||
            command.Status is not (StationCommandStatus.Sent or StationCommandStatus.Acknowledged or StationCommandStatus.Succeeded))
            throw new InvalidOperationException();
        var item = await db.SwapItems.SingleAsync(x => x.SwapItemId == command.SwapItemId, ct);
        var plan = await db.SwapItemPlans.SingleAsync(x => x.SwapItemId == item.SwapItemId, ct);
        var session = await db.SwapSessions.SingleAsync(x => x.SwapSessionId == item.SwapSessionId, ct);
        if (session.StationId != e.StationId || session.EndedAt is not null)
            throw new InvalidOperationException();
        return (item, plan, session, command);
    }
    private async Task QueueSwapCommandAsync(long stationId, long slotId, long itemId,
        string commandType, string step, DateTime now, CancellationToken ct)
    {
        var command = new StationCommand { StationId = stationId, SlotId = slotId, SwapItemId = itemId,
            CommandType = commandType,
            Payload = JsonSerializer.Serialize(new { version = 1, step }),
            Status = StationCommandStatus.Pending, CreatedAt = now };
        db.StationCommands.Add(command);
        await db.SaveChangesAsync(ct);
        db.CommandDeliveries.Add(new CommandDelivery { CommandId = command.CommandId,
            DeadlineAt = now.AddSeconds(policyOptions.Value.CommandTimeoutSeconds *
                (policyOptions.Value.MaximumCommandRedeliveries + 1)) });
    }
    private async Task ConfirmReturnedAsync(StationEvent e, DateTime now, CancellationToken ct)
    {
        var (item, plan, session, command) = await CorrelatedSwapAsync(e, "RETURN", ct);
        if (item.Status != SwapItemStatus.Pending) throw new InvalidOperationException();
        if (e.SlotId != plan.PlannedReturnSlotId || e.BatteryId != plan.ExpectedReturnedBatteryId)
        {
            await RecordUnexpectedPhysicalAsync(e, session, true, now, ct);
            return;
        }
        var slot = await db.Slots.SingleAsync(x => x.SlotId == plan.PlannedReturnSlotId, ct);
        var battery = await db.Batteries.SingleAsync(x => x.BatteryId == plan.ExpectedReturnedBatteryId, ct);
        if (slot.DoorStatus != SlotDoorStatus.Open || slot.LockStatus != SlotLockStatus.Unlocked ||
            battery.LocationType != BatteryLocationType.Vehicle || battery.CurrentSlotId is not null ||
            await db.Batteries.AnyAsync(x => x.CurrentSlotId == slot.SlotId, ct) ||
            !await db.BatteryAssignments.AnyAsync(x => x.BatteryId == battery.BatteryId &&
                x.VehicleId == session.VehicleId && x.EndedAt == null, ct)) throw new InvalidOperationException();
        battery.LocationType = BatteryLocationType.Slot; battery.CurrentSlotId = slot.SlotId;
        item.ReturnedBatteryId = battery.BatteryId; item.ReturnSlotId = slot.SlotId;
        item.ReturnedAt = now; item.Status = SwapItemStatus.ReturnConfirmed;
        if (command.Status == StationCommandStatus.Timeout)
        {
            session.FailureReason = "Late physical return after timeout; reconciliation required.";
            await AddSwapReconciliationAlertAsync(e, session, now, ct);
        }
        await QueueSwapCommandAsync(session.StationId, slot.SlotId, item.SwapItemId,
            "LOCK_DOOR", "RETURN", now, ct);
    }
    private async Task ConfirmIssuedAsync(StationEvent e, DateTime now, CancellationToken ct)
    {
        var (item, plan, session, command) = await CorrelatedSwapAsync(e, "ISSUE", ct);
        if (item.Status != SwapItemStatus.ReturnConfirmed || item.ReturnedBatteryId is null)
            throw new InvalidOperationException();
        if (e.SlotId != plan.PlannedIssueSlotId || e.BatteryId != plan.PlannedIssuedBatteryId)
        {
            await RecordUnexpectedPhysicalAsync(e, session, false, now, ct);
            return;
        }
        var returnSlot = await db.Slots.SingleAsync(x => x.SlotId == plan.PlannedReturnSlotId, ct);
        var issueSlot = await db.Slots.SingleAsync(x => x.SlotId == plan.PlannedIssueSlotId, ct);
        var battery = await db.Batteries.SingleAsync(x => x.BatteryId == plan.PlannedIssuedBatteryId, ct);
        if (returnSlot.DoorStatus != SlotDoorStatus.Closed || returnSlot.LockStatus != SlotLockStatus.Locked ||
            issueSlot.DoorStatus != SlotDoorStatus.Open || issueSlot.LockStatus != SlotLockStatus.Unlocked ||
            battery.LocationType != BatteryLocationType.Slot || battery.CurrentSlotId != issueSlot.SlotId ||
            await db.BatteryAssignments.AnyAsync(x => x.BatteryId == battery.BatteryId && x.EndedAt == null))
            throw new InvalidOperationException();
        var old = await db.BatteryAssignments.SingleAsync(x => x.BatteryId == item.ReturnedBatteryId &&
            x.VehicleId == session.VehicleId && x.EndedAt == null, ct);
        old.EndedAt = now;
        db.BatteryAssignments.Add(new BatteryAssignment { BatteryId = battery.BatteryId,
            VehicleId = session.VehicleId, AssignedAt = now, AssignmentSource = AssignmentSource.Swap });
        battery.LocationType = BatteryLocationType.Vehicle; battery.CurrentSlotId = null;
        item.IssuedBatteryId = battery.BatteryId; item.IssueSlotId = issueSlot.SlotId;
        item.IssuedAt = now; item.Status = SwapItemStatus.IssueConfirmed;
        if (command.Status == StationCommandStatus.Timeout)
        {
            session.FailureReason = "Late physical issue after timeout; reconciliation required.";
            await AddSwapReconciliationAlertAsync(e, session, now, ct);
        }
        await QueueSwapCommandAsync(session.StationId, issueSlot.SlotId, item.SwapItemId,
            "LOCK_DOOR", "ISSUE", now, ct);
    }
    private async Task TryAdvanceSwapAsync(long itemId, DateTime now, CancellationToken ct)
    {
        var item = await db.SwapItems.SingleAsync(x => x.SwapItemId == itemId, ct);
        var plan = await db.SwapItemPlans.SingleAsync(x => x.SwapItemId == itemId, ct);
        var session = await db.SwapSessions.SingleAsync(x => x.SwapSessionId == item.SwapSessionId, ct);
        if (session.EndedAt is not null) return;
        if (session.FailureReason is not null) return;
        if (item.Status == SwapItemStatus.ReturnConfirmed)
        {
            var slot = await db.Slots.SingleAsync(x => x.SlotId == plan.PlannedReturnSlotId, ct);
            if (slot.DoorStatus != SlotDoorStatus.Closed || slot.LockStatus != SlotLockStatus.Locked) return;
            if (await db.StationCommands.AnyAsync(x => x.SwapItemId == itemId &&
                x.CommandType == "UNLOCK_DOOR" && x.SlotId == plan.PlannedIssueSlotId, ct)) return;
            var issue = await db.Batteries.SingleAsync(x => x.BatteryId == plan.PlannedIssuedBatteryId, ct);
            var policy = policyOptions.Value;
            if (issue.LocationType != BatteryLocationType.Slot || issue.CurrentSlotId != plan.PlannedIssueSlotId ||
                issue.OperationalStatus != BatteryOperationalStatus.Normal || issue.Soc < policy.MinimumIssueSoc ||
                issue.Soh < policy.MinimumIssueSoh || issue.Temperature < policy.MinimumTemperature ||
                issue.Temperature > policy.MaximumTemperature ||
                issue.LastTelemetryAt < now.AddSeconds(-policy.TelemetryMaxAgeSeconds)) return;
            await QueueSwapCommandAsync(session.StationId, plan.PlannedIssueSlotId, itemId,
                "UNLOCK_DOOR", "ISSUE", now, ct);
        }
        else if (item.Status == SwapItemStatus.IssueConfirmed)
        {
            var slot = await db.Slots.SingleAsync(x => x.SlotId == plan.PlannedIssueSlotId, ct);
            if (slot.DoorStatus != SlotDoorStatus.Closed || slot.LockStatus != SlotLockStatus.Locked) return;
            item.Status = SwapItemStatus.Completed;
            var reservations = await db.ResourceReservations.Where(x => x.OwnerType == "SWAP" &&
                x.OwnerId == session.SwapSessionId && x.ReleasedAt == null).ToListAsync(ct);
            foreach (var r in reservations.Where(x =>
                (x.ResourceType == "BATTERY" && (x.ResourceId == plan.ExpectedReturnedBatteryId || x.ResourceId == plan.PlannedIssuedBatteryId)) ||
                (x.ResourceType == "SLOT" && (x.ResourceId == plan.PlannedReturnSlotId || x.ResourceId == plan.PlannedIssueSlotId))))
            { r.ReleasedAt = now; r.ReleaseReason = "Swap item completed"; }
            var next = await db.SwapItems.Where(x => x.SwapSessionId == session.SwapSessionId &&
                x.SequenceNumber == item.SequenceNumber + 1).SingleOrDefaultAsync(ct);
            if (next is not null)
            {
                var nextPlan = await db.SwapItemPlans.SingleAsync(x => x.SwapItemId == next.SwapItemId, ct);
                await QueueSwapCommandAsync(session.StationId, nextPlan.PlannedReturnSlotId,
                    next.SwapItemId, "UNLOCK_DOOR", "RETURN", now, ct);
            }
            else
            {
                session.Status = SwapSessionStatus.Completed; session.EndedAt = now;
                foreach (var r in reservations.Where(x => x.ReleasedAt == null))
                { r.ReleasedAt = now; r.ReleaseReason = "Swap completed"; }
            }
        }
    }
    private async Task RecordUnexpectedPhysicalAsync(StationEvent e, SwapSession session,
        bool returned, DateTime now, CancellationToken ct)
    {
        if (e.BatteryId is null || e.SlotId is null) throw new InvalidOperationException();
        var slot = await db.Slots.SingleAsync(x => x.SlotId == e.SlotId, ct);
        var battery = await db.Batteries.SingleAsync(x => x.BatteryId == e.BatteryId, ct);
        if (slot.StationId != session.StationId) throw new InvalidOperationException();
        if (returned)
        {
            if (!await db.Batteries.AnyAsync(x => x.CurrentSlotId == slot.SlotId && x.BatteryId != battery.BatteryId, ct))
            { battery.LocationType = BatteryLocationType.Slot; battery.CurrentSlotId = slot.SlotId; }
            else { battery.LocationType = BatteryLocationType.Unknown; battery.CurrentSlotId = null; }
        }
        else
        {
            battery.LocationType = battery.CurrentSlotId == slot.SlotId
                ? BatteryLocationType.Vehicle : BatteryLocationType.Unknown;
            battery.CurrentSlotId = null;
        }
        session.FailureReason = "Unexpected physical battery movement; reconciliation required.";
        await AddSwapReconciliationAlertAsync(e, session, now, ct, returned ? "InvalidBatteryReturn" : "SwapNeedsReconciliation");
    }
    private async Task AddSwapReconciliationAlertAsync(StationEvent e, SwapSession session,
        DateTime now, CancellationToken ct, string type = "SwapNeedsReconciliation")
    {
        var episode = $"SWAP_DISCREPANCY:{session.SwapSessionId}:{e.EventId}";
        if (await db.Alerts.AnyAsync(x => x.StationId == session.StationId && x.EpisodeKey == episode &&
            x.Status != AlertStatus.Resolved, ct)) return;
        db.Alerts.Add(new Alert { StationId = session.StationId, EventId = e.EventId,
            EpisodeKey = episode, AlertType = type, Severity = AlertSeverity.Error,
            Title = "Swap physical state requires reconciliation",
            Description = "Unexpected or late battery movement; reservations remain held.",
            Status = AlertStatus.Open, CreatedAt = now });
    }
}
