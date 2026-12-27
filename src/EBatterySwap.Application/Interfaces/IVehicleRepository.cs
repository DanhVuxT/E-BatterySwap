using EBatterySwap.Domain.Entities;
namespace EBatterySwap.Application.Interfaces;
public interface IVehicleRepository
{
    Task<Vehicle?> FindOwnedAsync(long id, long userId, CancellationToken ct);
    Task<Vehicle?> FindByIdAsync(long id, CancellationToken ct);
    Task<(IReadOnlyList<Vehicle> Items, int Total)> ListAllAsync(int page, int pageSize, CancellationToken ct);
    Task<bool> HasOpenSwapAsync(long vehicleId, CancellationToken ct);
    Task<bool> PlateExistsAsync(string plate, long? exceptId, CancellationToken ct);
    Task<(IReadOnlyList<Vehicle> Items, int Total)> ListOwnedAsync(long userId, int page, int pageSize, CancellationToken ct);
    void Add(Vehicle vehicle);
    Task<int> CountActiveAssignmentsAsync(long vehicleId, CancellationToken ct);
}
