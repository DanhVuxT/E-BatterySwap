using System.Text.Json;
using EBatterySwap.Domain.Entities;
using EBatterySwap.Domain.Enums;
using Microsoft.EntityFrameworkCore;

namespace EBatterySwap.Infrastructure.BackgroundJobs;

public sealed partial class StationEventProcessor
{
    private async Task ReconcileChargingSnapshotAsync(StationEvent e, StationCommand request,
        long sourceId, SnapshotPayload snapshot, DateTime now, CancellationToken ct)
    {
        if (request.Status == StationCommandStatus.Succeeded) return;
        if (request.Status is not (StationCommandStatus.Sent or StationCommandStatus.Acknowledged or StationCommandStatus.Timeout) ||
            e.OccurredAt < request.CreatedAt) throw new InvalidOperationException("Snapshot is not a fresh charging reconciliation.");
        var source = await db.StationCommands.SingleAsync(x => x.CommandId == sourceId, ct);
        if (source.StationId != e.StationId || source.SlotId != request.SlotId ||
            source.CommandType is not ("START_CHARGING" or "STOP_CHARGING")) throw new InvalidOperationException();
        using var payload = JsonDocument.Parse(source.Payload ?? "{}");
        var batteryId = payload.RootElement.GetProperty("batteryId").GetInt64();
        var evidence = snapshot.Slots.SingleOrDefault(x => x.SlotId == source.SlotId);
        // A fence proves the device retired earlier charging commands for this slot.
        // Old or legacy snapshots without this acknowledgement must keep reservations.
        if (evidence is null || evidence.BatteryId != batteryId || evidence.Charging is null ||
            evidence.ChargingFence != request.CommandId ||
            !evidence.DoorStatus.Equals("CLOSED", StringComparison.OrdinalIgnoreCase) ||
            !evidence.LockStatus.Equals("LOCKED", StringComparison.OrdinalIgnoreCase)) return;
        var battery = await db.Batteries.SingleAsync(x => x.BatteryId == batteryId, ct);
        if (battery.LocationType != BatteryLocationType.Slot || battery.CurrentSlotId != source.SlotId ||
            await db.BatteryAssignments.AnyAsync(x => x.BatteryId == batteryId && x.EndedAt == null, ct))
            throw new InvalidOperationException("Charging snapshot does not match battery ownership/location.");
        var session = source.ChargingSessionId is long sessionId
            ? await db.ChargingSessions.SingleAsync(x => x.ChargingSessionId == sessionId, ct) : null;
        if (session is not null && session.Status != ChargingSessionStatus.Charging) return;
        var ownerId = session?.ChargingSessionId ?? source.CommandId;
        var reservations = await db.ResourceReservations.Where(x => x.OwnerType == "CHARGING" &&
            x.OwnerId == ownerId && x.ReleasedAt == null &&
            ((x.ResourceType == "BATTERY" && x.ResourceId == batteryId) ||
             (x.ResourceType == "SLOT" && x.ResourceId == source.SlotId))).ToListAsync(ct);
        if (reservations.Count != 2) throw new InvalidOperationException("Charging resource ownership is incomplete.");
        foreach (var old in await db.StationCommands.Where(x => x.StationId == source.StationId &&
            x.SlotId == source.SlotId && x.CommandId < request.CommandId &&
            (x.CommandType == "START_CHARGING" || x.CommandType == "STOP_CHARGING") &&
            (x.Status == StationCommandStatus.Pending || x.Status == StationCommandStatus.Sent ||
             x.Status == StationCommandStatus.Acknowledged)).ToListAsync(ct))
        { old.Status = StationCommandStatus.Cancelled; old.CompletedAt = now; }
        if (evidence.Charging.Value)
        {
            if (session is null)
            {
                if (source.CommandType != "START_CHARGING" || await db.ChargingSessions.AnyAsync(x =>
                    (x.BatteryId == batteryId || x.SlotId == source.SlotId) && x.Status == ChargingSessionStatus.Charging, ct))
                    throw new InvalidOperationException();
                // First physically confirmed time, not an invented historical start timestamp.
                session = new ChargingSession { BatteryId = batteryId, SlotId = source.SlotId!.Value,
                    StartedAt = e.OccurredAt, StartSoc = battery.Soc, Status = ChargingSessionStatus.Charging };
                db.ChargingSessions.Add(session); await db.SaveChangesAsync(ct);
                source.ChargingSessionId = session.ChargingSessionId;
                foreach (var reservation in reservations) reservation.OwnerId = session.ChargingSessionId;
                source.Status = StationCommandStatus.Succeeded; source.CompletedAt = now;
            }
            // Snapshot is not stop evidence. Retain ownership and request a physical stop.
            await db.SaveChangesAsync(ct);
            if (!await db.StationCommands.AnyAsync(x => x.ChargingSessionId == session.ChargingSessionId &&
                x.CommandType == "STOP_CHARGING" && (x.Status == StationCommandStatus.Pending ||
                x.Status == StationCommandStatus.Sent || x.Status == StationCommandStatus.Acknowledged), ct))
            {
                var priorStop = source.CommandType == "STOP_CHARGING"
                    ? JsonSerializer.Deserialize<ChargingStopPayload>(source.Payload!, new JsonSerializerOptions(JsonSerializerDefaults.Web)) : null;
                await QueueStopChargingAsync(session, source.StationId,
                    priorStop?.Reason ?? "Reconciled charging; safe stop requested", now, ct);
            }
        }
        else
        {
            if (session is not null)
            {
                if (e.OccurredAt < session.StartedAt) throw new InvalidOperationException();
                var stop = source.CommandType == "STOP_CHARGING"
                    ? JsonSerializer.Deserialize<ChargingStopPayload>(source.Payload!, new JsonSerializerOptions(JsonSerializerDefaults.Web)) : null;
                session.Status = stop?.Outcome switch
                {
                    "Completed" => ChargingSessionStatus.Completed,
                    "Failed" => ChargingSessionStatus.Failed,
                    _ => ChargingSessionStatus.Interrupted
                };
                session.EndedAt = e.OccurredAt; session.EndSoc = battery.Soc;
                session.StopReason = stop?.Reason ?? "Station snapshot confirmed charging stopped";
            }
            foreach (var reservation in reservations)
            { reservation.ReleasedAt = now; reservation.ReleaseReason = "Charging snapshot and device command fence confirmed stopped"; }
            source.Status = session is null ? StationCommandStatus.Cancelled : StationCommandStatus.Succeeded;
            source.CompletedAt = now;
        }
        request.Status = StationCommandStatus.Succeeded; request.CompletedAt = now;
    }
}
