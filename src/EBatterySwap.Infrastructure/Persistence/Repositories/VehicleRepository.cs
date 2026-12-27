using EBatterySwap.Application.Interfaces;
using EBatterySwap.Domain.Entities;
using Microsoft.EntityFrameworkCore;
namespace EBatterySwap.Infrastructure.Persistence.Repositories;
public sealed class VehicleRepository(ApplicationDbContext db) : IVehicleRepository
{
    public Task<Vehicle?> FindOwnedAsync(long id, long userId, CancellationToken ct) =>
        db.Vehicles.SingleOrDefaultAsync(x => x.VehicleId == id && x.UserId == userId, ct);
    public Task<Vehicle?> FindByIdAsync(long id, CancellationToken ct) =>
        db.Vehicles.SingleOrDefaultAsync(x => x.VehicleId == id, ct);
    public async Task<(IReadOnlyList<Vehicle> Items, int Total)> ListAllAsync(int page, int pageSize, CancellationToken ct)
    {
        var query = db.Vehicles.AsNoTracking();
        return (await query.OrderBy(x => x.VehicleId).Skip((page - 1) * pageSize).Take(pageSize).ToListAsync(ct), await query.CountAsync(ct));
    }
    public Task<bool> HasOpenSwapAsync(long vehicleId, CancellationToken ct) =>
        db.SwapSessions.AnyAsync(x => x.VehicleId == vehicleId && x.EndedAt == null, ct);
    public Task<bool> PlateExistsAsync(string plate, long? exceptId, CancellationToken ct) =>
        db.Vehicles.AnyAsync(x => x.LicensePlate.Trim().ToUpper() == plate && (!exceptId.HasValue || x.VehicleId != exceptId.Value), ct);
    public async Task<(IReadOnlyList<Vehicle> Items, int Total)> ListOwnedAsync(long userId, int page, int pageSize, CancellationToken ct)
    {
        var query = db.Vehicles.AsNoTracking().Where(x => x.UserId == userId);
        var total = await query.CountAsync(ct);
        var items = await query.OrderBy(x => x.VehicleId).Skip((page - 1) * pageSize).Take(pageSize).ToListAsync(ct);
        return (items, total);
    }
    public void Add(Vehicle vehicle) => db.Vehicles.Add(vehicle);
    public Task<int> CountActiveAssignmentsAsync(long vehicleId, CancellationToken ct) =>
        db.BatteryAssignments.CountAsync(x => x.VehicleId == vehicleId && x.EndedAt == null, ct);
}
