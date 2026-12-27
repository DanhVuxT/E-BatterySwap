using EBatterySwap.Domain.Entities;

namespace EBatterySwap.Application.Interfaces;

public interface IStationGatewayRepository
{
    Task<StationCredential?> FindCredentialAsync(string keyIdentifier, CancellationToken ct);
    Task<Station?> FindStationAsync(long stationId, CancellationToken ct);
    Task<IReadOnlyList<StationCredential>> FindActiveCredentialsAsync(long stationId, CancellationToken ct);
    void AddCredential(StationCredential credential);
    Task<IReadOnlyList<StationCommand>> FindPollCandidatesAsync(long stationId, DateTime now, int take, CancellationToken ct);
    Task<CommandDelivery?> FindDeliveryAsync(long commandId, CancellationToken ct);
    Task<StationCommand?> FindCommandAsync(long commandId, CancellationToken ct);
    Task<Slot?> FindSlotAsync(long slotId, CancellationToken ct);
    Task<Battery?> FindBatteryAsync(long batteryId, CancellationToken ct);
    Task<StationEvent?> FindEventAsync(long stationId, string identifier, CancellationToken ct);
    Task<SwapSession?> FindSwapSessionByItemAsync(long swapItemId, CancellationToken ct);
    void AddEvent(StationEvent stationEvent);
}
