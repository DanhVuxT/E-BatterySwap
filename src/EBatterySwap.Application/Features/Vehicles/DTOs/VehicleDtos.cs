using EBatterySwap.Domain.Entities;
using EBatterySwap.Domain.Enums;
namespace EBatterySwap.Application.Features.Vehicles.DTOs;
public sealed record CreateVehicleRequest(string LicensePlate, string ModelName, byte BatteryCapacityCount);
public sealed record UpdateVehicleRequest(string LicensePlate, string ModelName, byte BatteryCapacityCount, VehicleStatus Status);
public sealed record UpdateVehicleStatusRequest(VehicleStatus Status);
public sealed record VehicleDto(long VehicleId, long UserId, string LicensePlate, string ModelName, byte BatteryCapacityCount, VehicleStatus Status)
{
    public static VehicleDto From(Vehicle v) => new(v.VehicleId, v.UserId, v.LicensePlate, v.ModelName, v.BatteryCapacityCount, v.Status);
}
