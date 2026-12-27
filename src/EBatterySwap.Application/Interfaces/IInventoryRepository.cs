using EBatterySwap.Application.Features.Inventory;
using EBatterySwap.Domain.Entities;
using EBatterySwap.Domain.Enums;
using EBatterySwap.Application.Common.Policy;

namespace EBatterySwap.Application.Interfaces;

public interface IInventoryRepository
{
    Task<Station?> FindStationAsync(long id, CancellationToken ct);
    Task<Station?> FindStationByQrAsync(string qr, CancellationToken ct);
    Task<Station?> FindStationByCodeAsync(string code, CancellationToken ct);
    Task<(IReadOnlyList<Station> Items, int Total)> ListStationsAsync(int page, int pageSize, CancellationToken ct, string? search = null, StationOperationalStatus? status = null, StationListFilter? filter = null);
    Task<bool> StationCodeOrQrExistsAsync(string code, string qr, long? exceptId, CancellationToken ct);
    Task<bool> StationHasOpenSwapAsync(long stationId, CancellationToken ct);
    Task<int> CountIssueReadyAsync(long stationId, DateTime telemetryCutoff, OperationalPolicyOptions policy, CancellationToken ct);
    void AddStation(Station station);

    Task<Slot?> FindSlotAsync(long id, CancellationToken ct);
    Task<(IReadOnlyList<Slot> Items, int Total)> ListSlotsAsync(long stationId, int page, int pageSize, CancellationToken ct);
    Task<bool> SlotNumberExistsAsync(long stationId, short number, CancellationToken ct);
    Task<bool> SlotIsBusyAsync(long slotId, CancellationToken ct);
    void AddSlot(Slot slot);

    Task<Battery?> FindBatteryAsync(long id, CancellationToken ct);
    Task<(IReadOnlyList<Battery> Items, int Total)> ListBatteriesAsync(int page, int pageSize, CancellationToken ct, string? search = null, BatteryOperationalStatus? status = null);
    Task<bool> BatterySerialExistsAsync(string serial, CancellationToken ct);
    Task<bool> BatteryIsBusyAsync(long batteryId, CancellationToken ct);
    void AddBattery(Battery battery);
}
