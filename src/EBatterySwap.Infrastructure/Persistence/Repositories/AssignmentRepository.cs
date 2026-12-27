using EBatterySwap.Application.Interfaces;
using EBatterySwap.Domain.Entities;
using EBatterySwap.Domain.Enums;
using Microsoft.EntityFrameworkCore;

namespace EBatterySwap.Infrastructure.Persistence.Repositories;

public sealed class AssignmentRepository(ApplicationDbContext db) : IAssignmentRepository
{
    public Task<BatteryAssignment?> FindByIdAsync(long assignmentId, CancellationToken ct) =>
        db.BatteryAssignments.Include(x => x.Battery).SingleOrDefaultAsync(x => x.AssignmentId == assignmentId, ct);
    public Task<Vehicle?> FindVehicleWithOwnerAsync(long vehicleId, CancellationToken ct) =>
        db.Vehicles.Include(x => x.User).SingleOrDefaultAsync(x => x.VehicleId == vehicleId, ct);
    public async Task<IReadOnlyList<Battery>> FindBatteriesAsync(IReadOnlyList<long> ids, CancellationToken ct) =>
        await db.Batteries.Where(x => ids.Contains(x.BatteryId)).OrderBy(x => x.BatteryId).ToListAsync(ct);
    public Task<int> CountActiveForVehicleAsync(long vehicleId, CancellationToken ct) =>
        db.BatteryAssignments.CountAsync(x => x.VehicleId == vehicleId && x.EndedAt == null, ct);
    public Task<bool> HasActiveAssignmentAsync(long batteryId, CancellationToken ct) =>
        db.BatteryAssignments.AnyAsync(x => x.BatteryId == batteryId && x.EndedAt == null, ct);
    public async Task<bool> HasActiveChargeOrReservationAsync(long batteryId, CancellationToken ct) =>
        await db.ChargingSessions.AnyAsync(x => x.BatteryId == batteryId && x.Status == ChargingSessionStatus.Charging, ct) ||
        await db.ResourceReservations.AnyAsync(x => x.ResourceType == "BATTERY" && x.ResourceId == batteryId && x.ReleasedAt == null, ct);
    public async Task<(IReadOnlyList<BatteryAssignment> Items, int Total)> ListAsync(long? vehicleId,
        long? batteryId, bool initialOnly, int page, int pageSize, CancellationToken ct,
        EBatterySwap.Application.Features.Assignments.HandoverQueryRequest? filter = null)
    {
        var q = db.BatteryAssignments.AsNoTracking().AsQueryable();
        if (vehicleId.HasValue) q = q.Where(x => x.VehicleId == vehicleId.Value);
        if (batteryId.HasValue) q = q.Where(x => x.BatteryId == batteryId.Value);
        if (initialOnly) q = q.Where(x => x.AssignmentSource == AssignmentSource.InitialHandover);
        if (filter?.RecordedByUserId is long actor) q = q.Where(x => x.RecordedByUserId == actor);
        if (filter?.CustomerId is long customer) q = q.Where(x => x.Vehicle.UserId == customer);
        if (filter?.From is DateTimeOffset from) { var utc = from.UtcDateTime; q = q.Where(x => x.AssignedAt >= utc); }
        if (filter?.To is DateTimeOffset to) { var utc = to.UtcDateTime; q = q.Where(x => x.AssignedAt <= utc); }
        return (await q.Include(x => x.Battery).OrderByDescending(x => x.AssignedAt).ThenByDescending(x => x.AssignmentId)
            .Skip((page - 1) * pageSize).Take(pageSize).ToListAsync(ct), await q.CountAsync(ct));
    }
    public void Add(BatteryAssignment assignment) => db.BatteryAssignments.Add(assignment);
}
