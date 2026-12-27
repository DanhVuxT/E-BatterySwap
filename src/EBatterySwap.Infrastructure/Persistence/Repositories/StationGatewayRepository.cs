using EBatterySwap.Application.Interfaces;
using EBatterySwap.Domain.Entities;
using Microsoft.EntityFrameworkCore;
using EBatterySwap.Domain.Enums;

namespace EBatterySwap.Infrastructure.Persistence.Repositories;

public sealed class StationGatewayRepository(ApplicationDbContext db) : IStationGatewayRepository
{
    public Task<StationCredential?> FindCredentialAsync(string keyIdentifier, CancellationToken ct) =>
        db.StationCredentials.AsNoTracking().SingleOrDefaultAsync(x => x.KeyIdentifier == keyIdentifier, ct);
    public Task<Station?> FindStationAsync(long stationId, CancellationToken ct) =>
        db.Stations.SingleOrDefaultAsync(x => x.StationId == stationId, ct);
    public async Task<IReadOnlyList<StationCredential>> FindActiveCredentialsAsync(long stationId, CancellationToken ct) =>
        await db.StationCredentials.Where(x => x.StationId == stationId && x.RevokedAt == null).ToListAsync(ct);
    public void AddCredential(StationCredential credential) => db.StationCredentials.Add(credential);
    public async Task<IReadOnlyList<StationCommand>> FindPollCandidatesAsync(long stationId, DateTime now, int take, CancellationToken ct) =>
        await db.StationCommands.Where(c => c.StationId == stationId &&
            (c.Status == StationCommandStatus.Pending || c.Status == StationCommandStatus.Sent) &&
            db.CommandDeliveries.Any(d => d.CommandId == c.CommandId && d.DeadlineAt > now &&
                d.AttemptCount < 3 && (d.LeaseUntil == null || d.LeaseUntil <= now)))
            .OrderBy(c => c.CreatedAt).ThenBy(c => c.CommandId).Take(take).ToListAsync(ct);
    public Task<CommandDelivery?> FindDeliveryAsync(long commandId, CancellationToken ct) =>
        db.CommandDeliveries.SingleOrDefaultAsync(x => x.CommandId == commandId, ct);
    public Task<StationCommand?> FindCommandAsync(long commandId, CancellationToken ct) =>
        db.StationCommands.AsNoTracking().SingleOrDefaultAsync(x => x.CommandId == commandId, ct);
    public Task<Slot?> FindSlotAsync(long slotId, CancellationToken ct) =>
        db.Slots.AsNoTracking().SingleOrDefaultAsync(x => x.SlotId == slotId, ct);
    public Task<Battery?> FindBatteryAsync(long batteryId, CancellationToken ct) =>
        db.Batteries.AsNoTracking().Include(x => x.CurrentSlot).SingleOrDefaultAsync(x => x.BatteryId == batteryId, ct);
    public Task<StationEvent?> FindEventAsync(long stationId, string identifier, CancellationToken ct) =>
        db.StationEvents.AsNoTracking().SingleOrDefaultAsync(x => x.StationId == stationId && x.EventIdentifier == identifier, ct);
    public void AddEvent(StationEvent stationEvent) => db.StationEvents.Add(stationEvent);
    public Task<SwapSession?> FindSwapSessionByItemAsync(long swapItemId, CancellationToken ct) =>
        db.SwapSessions.SingleOrDefaultAsync(x => db.SwapItems.Any(i => i.SwapItemId == swapItemId && i.SwapSessionId == x.SwapSessionId), ct);
}
