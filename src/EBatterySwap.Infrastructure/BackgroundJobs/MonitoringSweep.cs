using EBatterySwap.Domain.Entities;
using EBatterySwap.Domain.Enums;
using EBatterySwap.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using EBatterySwap.Application.Common.Policy;

namespace EBatterySwap.Infrastructure.BackgroundJobs;

public sealed class MonitoringSweepWorker(IServiceScopeFactory scopes, ILogger<MonitoringSweepWorker> logger)
    : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                using var scope = scopes.CreateScope();
                await scope.ServiceProvider.GetRequiredService<MonitoringSweep>().RunOnceAsync(stoppingToken);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested) { break; }
            catch (Exception ex) { logger.LogError(ex, "Monitoring sweep failed."); }
            try { await Task.Delay(TimeSpan.FromSeconds(5), stoppingToken); }
            catch (OperationCanceledException) { break; }
        }
    }
}

public sealed class MonitoringSweep(ApplicationDbContext db, TimeProvider clock, IOptions<OperationalPolicyOptions> options)
{
    public Task RunOnceAsync(CancellationToken ct) => db.Database.CreateExecutionStrategy().ExecuteAsync(async () =>
    {
        await using var tx = await db.Database.BeginTransactionAsync(System.Data.IsolationLevel.Serializable, ct);
        var now = clock.GetUtcNow().UtcDateTime;
        var overdue = await db.StationCommands.Where(c =>
            c.Status != StationCommandStatus.Succeeded && c.Status != StationCommandStatus.Failed &&
            c.Status != StationCommandStatus.Timeout && c.Status != StationCommandStatus.Cancelled &&
            db.CommandDeliveries.Any(d => d.CommandId == c.CommandId && d.DeadlineAt <= now))
            .OrderBy(c => c.CommandId).Take(100).ToListAsync(ct);
        foreach (var command in overdue)
        {
            command.Status = StationCommandStatus.Timeout;
            command.CompletedAt = now;
            if (command.SwapItemId is long itemId)
            {
                var session = await db.SwapSessions.SingleAsync(s => db.SwapItems.Any(i =>
                    i.SwapItemId == itemId && i.SwapSessionId == s.SwapSessionId), ct);
                if (session.EndedAt is null)
                {
                    session.Status = SwapSessionStatus.InProgress;
                    session.FailureReason = "Command timed out; physical state requires reconciliation.";
                    await AddAlertAsync(command.StationId, $"SWAP_RECONCILE:{session.SwapSessionId}",
                        "SwapNeedsReconciliation", "Swap requires reconciliation", now, ct);
                }
            }
            await AddAlertAsync(command.StationId, $"COMMAND_TIMEOUT:{command.CommandId}",
                "CommandTimeout", "Station command timed out", now, ct);
        }
        var offline = await db.Stations.Where(s => s.ConnectionStatus == StationConnectionStatus.Online &&
            (s.LastSeenAt == null || s.LastSeenAt < now.AddSeconds(-options.Value.OfflineAfterSeconds)))
            .OrderBy(s => s.StationId).Take(100).ToListAsync(ct);
        foreach (var station in offline)
        {
            station.ConnectionStatus = StationConnectionStatus.Offline;
            await AddAlertAsync(station.StationId,
                $"OFFLINE:{station.StationId}:{station.LastSeenAt?.Ticks ?? 0}",
                "Offline", "Station stopped sending heartbeats", now, ct);
        }
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
    });

    private async Task AddAlertAsync(long stationId, string episode, string type,
        string title, DateTime now, CancellationToken ct)
    {
        if (await db.Alerts.AnyAsync(x => x.StationId == stationId && x.EpisodeKey == episode &&
            x.Status != AlertStatus.Resolved, ct)) return;
        db.Alerts.Add(new Alert { StationId = stationId, EpisodeKey = episode, AlertType = type,
            Severity = AlertSeverity.Warning, Title = title, Status = AlertStatus.Open, CreatedAt = now });
    }
}
