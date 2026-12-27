using EBatterySwap.Domain.Entities;
using EBatterySwap.Application.Common.Policy;

namespace EBatterySwap.Application.Interfaces;

public interface IMonitoringRepository
{
    Task<StationCommand?> FindCommandAsync(long id, CancellationToken ct);
    Task<(IReadOnlyList<StationCommand> Items, int Total)> ListCommandsAsync(long? stationId, int page, int pageSize, CancellationToken ct);
    Task<CommandDelivery?> FindDeliveryAsync(long commandId, CancellationToken ct);
    Task<StationEvent?> FindEventAsync(long id, CancellationToken ct);
    Task<(IReadOnlyList<StationEvent> Items, int Total)> ListEventsAsync(long? stationId, int page, int pageSize, CancellationToken ct);
    Task<Alert?> FindAlertAsync(long id, CancellationToken ct);
    Task<(IReadOnlyList<Alert> Items, int Total)> ListAlertsAsync(long? stationId, int page, int pageSize, CancellationToken ct);
    Task<(int Online, int Offline, int OpenSwaps, int ActiveCharges, int UnresolvedAlerts)> SummaryAsync(CancellationToken ct);
    Task<int> CountReadyBatteriesAsync(DateTime telemetryCutoff, OperationalPolicyOptions policy, CancellationToken ct);
}
