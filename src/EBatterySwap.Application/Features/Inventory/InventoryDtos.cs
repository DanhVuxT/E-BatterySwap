using EBatterySwap.Domain.Entities;
using EBatterySwap.Domain.Enums;

namespace EBatterySwap.Application.Features.Inventory;

public sealed record StationDto(long StationId, string StationCode, string StationName, string Address,
    decimal? Latitude, decimal? Longitude, StationOperationalStatus OperationalStatus,
    StationConnectionStatus ConnectionStatus, int AvailableBatteryCount, double? DistanceKm = null)
{
    public static StationDto From(Station station, int count) => new(station.StationId, station.StationCode,
        station.StationName, station.Address, station.Latitude, station.Longitude,
        station.OperationalStatus, station.ConnectionStatus, count);
}
public sealed record CreateStationRequest(string StationCode, string StationName, string Address,
    string QrIdentifier, decimal? Latitude, decimal? Longitude);
public sealed record UpdateStationRequest(string StationName, string Address, decimal? Latitude, decimal? Longitude);
public sealed record UpdateStationStatusRequest(StationOperationalStatus Status, string Reason);

public sealed record SlotDto(long SlotId, long StationId, short SlotNumber, SlotDoorStatus DoorStatus,
    SlotLockStatus LockStatus, SlotOperationalStatus OperationalStatus)
{
    public static SlotDto From(Slot slot) => new(slot.SlotId, slot.StationId, slot.SlotNumber,
        slot.DoorStatus, slot.LockStatus, slot.OperationalStatus);
}
public sealed record CreateSlotRequest(short SlotNumber);
public sealed record UpdateSlotStatusRequest(SlotOperationalStatus Status, string Reason);

public sealed record BatteryDto(long BatteryId, string SerialNumber, decimal? Soc, decimal? Soh,
    decimal? Temperature, int CycleCount, BatteryOperationalStatus OperationalStatus,
    BatteryLocationType LocationType, long? CurrentSlotId, DateTime? LastTelemetryAt)
{
    public static BatteryDto From(Battery battery) => new(battery.BatteryId, battery.SerialNumber,
        battery.Soc, battery.Soh, battery.Temperature, battery.CycleCount,
        battery.OperationalStatus, battery.LocationType, battery.CurrentSlotId, battery.LastTelemetryAt);
}
public sealed record CreateBatteryRequest(string SerialNumber);
public sealed record UpdateBatteryStatusRequest(BatteryOperationalStatus Status, string Reason);
public sealed record MoveStoredBatteryRequest(BatteryLocationType Destination, string Reason);
