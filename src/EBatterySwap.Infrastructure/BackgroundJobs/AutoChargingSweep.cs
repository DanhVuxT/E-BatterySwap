using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using EBatterySwap.Application.Common.Policy;
using EBatterySwap.Domain.Entities;
using EBatterySwap.Domain.Enums;
using EBatterySwap.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace EBatterySwap.Infrastructure.BackgroundJobs;

public sealed class AutoChargingWorker(IServiceScopeFactory scopes, ILogger<AutoChargingWorker> logger)
    : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                using var scope = scopes.CreateScope();
                await scope.ServiceProvider.GetRequiredService<AutoChargingSweep>().RunOnceAsync(stoppingToken);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested) { break; }
            catch (Exception ex) { logger.LogError(ex, "Auto charging sweep failed."); }
            try { await Task.Delay(TimeSpan.FromSeconds(5), stoppingToken); }
            catch (OperationCanceledException) { break; }
        }
    }
}

public sealed class AutoChargingSweep(ApplicationDbContext db, TimeProvider clock,
    IOptions<OperationalPolicyOptions> options)
{
    public Task RunOnceAsync(CancellationToken ct) => db.Database.CreateExecutionStrategy().ExecuteAsync(async () =>
    {
        await using var tx = await db.Database.BeginTransactionAsync(System.Data.IsolationLevel.Serializable, ct);
        var now = clock.GetUtcNow().UtcDateTime; var policy = options.Value;
        var items = await db.SwapItems.Where(x => x.Status == SwapItemStatus.Completed &&
            x.ReturnedBatteryId != null && x.ReturnSlotId != null)
            .OrderByDescending(x => x.SwapItemId).Take(50).ToListAsync(ct);
        foreach (var item in items)
        {
            var key = item.SwapItemId.ToString(System.Globalization.CultureInfo.InvariantCulture);
            if (await db.ApiRequestRecords.AnyAsync(x => x.ActorScope == "SYSTEM" &&
                x.OperationCode == "AUTO_CHARGE" && x.IdempotencyKey == key, ct)) continue;
            var battery = await db.Batteries.SingleAsync(x => x.BatteryId == item.ReturnedBatteryId, ct);
            var slot = await db.Slots.SingleAsync(x => x.SlotId == item.ReturnSlotId, ct);
            var station = await db.Stations.SingleAsync(x => x.StationId == slot.StationId, ct);
            if (battery.LocationType != BatteryLocationType.Slot || battery.CurrentSlotId != slot.SlotId ||
                battery.OperationalStatus != BatteryOperationalStatus.Normal || battery.Soc is null ||
                battery.Soc >= policy.MinimumIssueSoc || battery.Soh is null ||
                battery.Temperature is null || battery.Temperature < policy.MinimumTemperature ||
                battery.Temperature > policy.MaximumTemperature || battery.LastTelemetryAt is null ||
                battery.LastTelemetryAt < now.AddSeconds(-policy.TelemetryMaxAgeSeconds) ||
                slot.OperationalStatus != SlotOperationalStatus.Available ||
                slot.DoorStatus != SlotDoorStatus.Closed || slot.LockStatus != SlotLockStatus.Locked ||
                station.OperationalStatus != StationOperationalStatus.Active ||
                station.ConnectionStatus != StationConnectionStatus.Online || station.LastSeenAt is null ||
                station.LastSeenAt < now.AddSeconds(-policy.OfflineAfterSeconds) ||
                await db.BatteryAssignments.AnyAsync(x => x.BatteryId == battery.BatteryId && x.EndedAt == null, ct) ||
                await db.ChargingSessions.AnyAsync(x => x.BatteryId == battery.BatteryId &&
                    x.Status == ChargingSessionStatus.Charging, ct) ||
                await db.ResourceReservations.AnyAsync(x => x.ReleasedAt == null &&
                    ((x.ResourceType == "BATTERY" && x.ResourceId == battery.BatteryId) ||
                     (x.ResourceType == "SLOT" && x.ResourceId == slot.SlotId)), ct)) continue;
            var command = new StationCommand { StationId = station.StationId, SlotId = slot.SlotId,
                CommandType = "START_CHARGING",
                Payload = JsonSerializer.Serialize(new { version = 1, batteryId = battery.BatteryId }),
                Status = StationCommandStatus.Pending, CreatedAt = now };
            db.StationCommands.Add(command); await db.SaveChangesAsync(ct);
            db.CommandDeliveries.Add(new CommandDelivery { CommandId = command.CommandId,
                DeadlineAt = now.AddSeconds(policy.CommandTimeoutSeconds * (policy.MaximumCommandRedeliveries + 1)) });
            db.ResourceReservations.Add(new ResourceReservation { ResourceType = "BATTERY", ResourceId = battery.BatteryId,
                BatteryId = battery.BatteryId, OwnerType = "CHARGING", OwnerId = command.CommandId, CreatedAt = now });
            db.ResourceReservations.Add(new ResourceReservation { ResourceType = "SLOT", ResourceId = slot.SlotId,
                SlotId = slot.SlotId, OwnerType = "CHARGING", OwnerId = command.CommandId, CreatedAt = now });
            db.ApiRequestRecords.Add(new ApiRequestRecord { ActorScope = "SYSTEM", OperationCode = "AUTO_CHARGE",
                IdempotencyKey = key,
                RequestHash = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes($"{item.SwapItemId}:{battery.BatteryId}:{slot.SlotId}"))),
                ResourceType = "COMMAND", ResourceId = command.CommandId, ResponseStatus = 202,
                CreatedAt = now, ExpiresAt = now.AddDays(7) });
            db.OperationAudits.Add(new OperationAudit { ActorStationId = station.StationId,
                OperationCode = "AUTO_START_CHARGING", EntityType = "Battery", EntityId = battery.BatteryId,
                OccurredAt = now, CorrelationId = key });
            await db.SaveChangesAsync(ct);
            break;
        }
        await tx.CommitAsync(ct);
    });
}
