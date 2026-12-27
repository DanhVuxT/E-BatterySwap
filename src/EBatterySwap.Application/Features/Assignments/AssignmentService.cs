using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using EBatterySwap.Application.Common.Exceptions;
using EBatterySwap.Application.Common.Results;
using EBatterySwap.Application.Common.Validation;
using EBatterySwap.Application.Interfaces;
using EBatterySwap.Domain.Entities;
using EBatterySwap.Domain.Enums;
using FluentValidation;

namespace EBatterySwap.Application.Features.Assignments;

public sealed class AssignmentService(IAssignmentRepository assignments, IIdempotencyRepository requests,
    IVehicleRepository vehicles, IUserRepository users, ICurrentUser currentUser, IUnitOfWork unitOfWork,
    IOperationAuditRepository audits, TimeProvider clock, IValidator<CreateHandoverRequest> handoverValidator,
    IValidator<ReturnToStorageRequest> returnValidator,
    IValidator<PageRequest> pageValidator)
{
    private async Task RequireOperator(CancellationToken ct)
    {
        var actor = await users.FindByIdAsync(currentUser.UserId, ct);
        if (actor is null || actor.Status != UserStatus.Active || !actor.Role.IsActive ||
            actor.Role.RoleCode is not ("STAFF" or "ADMIN")) throw new ForbiddenException();
    }
    public async Task<HandoverDto> HandoverAsync(CreateHandoverRequest request, string? key, CancellationToken ct)
    {
        await RequireOperator(ct);
        await ValidationGuard.CheckAsync(handoverValidator, request, ct);
        if (string.IsNullOrWhiteSpace(key) || key.Length > 100 || key.Any(char.IsWhiteSpace))
            throw new EBatterySwap.Application.Common.Exceptions.ValidationException(
                new Dictionary<string, string[]> { ["Idempotency-Key"] = ["A key of 1–100 non-space characters is required."] });
        var normalizedIds = request.BatteryIds.OrderBy(x => x).ToArray();
        var hashInput = JsonSerializer.Serialize(new { request.VehicleId, BatteryIds = normalizedIds });
        var hash = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(hashInput)));
        var scope = $"USER:{currentUser.UserId}";
        return await unitOfWork.ExecuteSerializableAsync(async transactionCt =>
        {
            var existing = await requests.FindAsync(scope, "INITIAL_HANDOVER", key, transactionCt);
            if (existing is not null)
            {
                if (existing.RequestHash != hash) throw new ConflictException("Idempotency key was used with a different request.");
                if (existing.ResponseJson is null) throw new ConflictException("Original request is still in progress.");
                return JsonSerializer.Deserialize<HandoverDto>(existing.ResponseJson)!;
            }
            var vehicle = await assignments.FindVehicleWithOwnerAsync(request.VehicleId, transactionCt)
                ?? throw new NotFoundException("Vehicle", request.VehicleId);
            if (vehicle.Status != VehicleStatus.Active || vehicle.User.Status != UserStatus.Active)
                throw new ConflictException("Vehicle and owner must be active.");
            if (await vehicles.HasOpenSwapAsync(vehicle.VehicleId, transactionCt))
                throw new ConflictException("Vehicle has an open swap session.");
            var activeCount = await assignments.CountActiveForVehicleAsync(vehicle.VehicleId, transactionCt);
            if (activeCount + normalizedIds.Length > vehicle.BatteryCapacityCount)
                throw new ConflictException("Handover would exceed vehicle battery capacity.");
            var batteries = await assignments.FindBatteriesAsync(normalizedIds, transactionCt);
            if (batteries.Count != normalizedIds.Length)
                throw new NotFoundException("One or more batteries were not found.");
            foreach (var battery in batteries)
            {
                if (battery.OperationalStatus != BatteryOperationalStatus.Normal ||
                    battery.LocationType != BatteryLocationType.Storage || battery.CurrentSlotId is not null ||
                    await assignments.HasActiveAssignmentAsync(battery.BatteryId, transactionCt) ||
                    await assignments.HasActiveChargeOrReservationAsync(battery.BatteryId, transactionCt))
                    throw new ConflictException($"Battery {battery.BatteryId} is not available for initial handover.");
            }
            var now = clock.GetUtcNow().UtcDateTime;
            var created = new List<BatteryAssignment>(batteries.Count);
            foreach (var battery in batteries)
            {
                battery.LocationType = BatteryLocationType.Vehicle;
                var assignment = new BatteryAssignment { BatteryId = battery.BatteryId,
                    VehicleId = vehicle.VehicleId, AssignedAt = now, AssignmentSource = AssignmentSource.InitialHandover,
                    RecordedByUserId = currentUser.UserId };
                assignments.Add(assignment); created.Add(assignment);
            }
            await unitOfWork.SaveChangesAsync(transactionCt);
            var result = new HandoverDto(vehicle.VehicleId, now, currentUser.UserId,
                created.Select(AssignmentDto.From).ToArray());
            requests.Add(new ApiRequestRecord { ActorScope = scope, OperationCode = "INITIAL_HANDOVER",
                IdempotencyKey = key, RequestHash = hash, ResourceType = "VEHICLE", ResourceId = vehicle.VehicleId,
                ResponseStatus = 201, ResponseJson = JsonSerializer.Serialize(result), CreatedAt = now,
                ExpiresAt = now.AddDays(7) });
            audits.AddUserAction(currentUser.UserId, "INITIAL_HANDOVER", "Vehicle", vehicle.VehicleId,
                correlationId: key);
            await unitOfWork.SaveChangesAsync(transactionCt);
            return result;
        }, ct);
    }
    public async Task<PagedResult<AssignmentDto>> ListHandoversAsync(long? vehicleId, PageRequest request, CancellationToken ct)
    {
        await RequireOperator(ct);
        await ValidationGuard.CheckAsync(pageValidator, request, ct);
        var filter = request as HandoverQueryRequest;
        if (vehicleId is <= 0 || filter?.BatteryId is <= 0 || filter?.RecordedByUserId is <= 0 || filter?.CustomerId is <= 0 ||
            (filter?.From is { } from && filter.To is { } to && from > to))
            throw new EBatterySwap.Application.Common.Exceptions.ValidationException(new Dictionary<string, string[]> { ["filter"] = ["Invalid handover identifiers or date range."] });
        var (items, total) = await assignments.ListAsync(vehicleId, filter?.BatteryId, true, request.Page, request.PageSize, ct, filter);
        return new(items.Select(AssignmentDto.From).ToArray(), total, request.Page, request.PageSize);
    }
    public async Task<PagedResult<AssignmentDto>> ListVehicleAssignmentsAsync(long vehicleId, PageRequest request, CancellationToken ct)
    {
        await ValidationGuard.CheckAsync(pageValidator, request, ct);
        var vehicle = await assignments.FindVehicleWithOwnerAsync(vehicleId, ct) ?? throw new NotFoundException("Vehicle", vehicleId);
        var actor = await users.FindByIdAsync(currentUser.UserId, ct);
        if (actor is null || actor.Status != UserStatus.Active || !actor.Role.IsActive) throw new ForbiddenException();
        if (actor.Role.RoleCode == "CUSTOMER" && vehicle.UserId != actor.UserId) throw new NotFoundException("Vehicle", vehicleId);
        if (actor.Role.RoleCode is not ("CUSTOMER" or "STAFF" or "ADMIN")) throw new ForbiddenException();
        var (items, total) = await assignments.ListAsync(vehicleId, null, false, request.Page, request.PageSize, ct);
        return new(items.Select(AssignmentDto.From).ToArray(), total, request.Page, request.PageSize);
    }
    public async Task<PagedResult<AssignmentDto>> ListBatteryAssignmentsAsync(long batteryId, PageRequest request, CancellationToken ct)
    {
        await RequireOperator(ct);
        await ValidationGuard.CheckAsync(pageValidator, request, ct);
        var (items, total) = await assignments.ListAsync(null, batteryId, false, request.Page, request.PageSize, ct);
        return new(items.Select(AssignmentDto.From).ToArray(), total, request.Page, request.PageSize);
    }
    public async Task<AssignmentDto> ReturnToStorageAsync(long assignmentId,
        ReturnToStorageRequest request, CancellationToken ct)
    {
        await RequireOperator(ct); await ValidationGuard.CheckAsync(returnValidator, request, ct);
        return await unitOfWork.ExecuteSerializableAsync(async transactionCt =>
        {
            var assignment = await assignments.FindByIdAsync(assignmentId, transactionCt)
                ?? throw new NotFoundException("Assignment", assignmentId);
            if (assignment.EndedAt is not null || assignment.Battery.LocationType != BatteryLocationType.Vehicle ||
                assignment.Battery.CurrentSlotId is not null ||
                await vehicles.HasOpenSwapAsync(assignment.VehicleId, transactionCt) ||
                await assignments.HasActiveChargeOrReservationAsync(assignment.BatteryId, transactionCt))
                throw new ConflictException("Assignment cannot be returned while a physical workflow is active.");
            var now = clock.GetUtcNow().UtcDateTime;
            assignment.EndedAt = now;
            assignment.Battery.LocationType = BatteryLocationType.Storage;
            audits.AddUserAction(currentUser.UserId, "RETURN_TO_STORAGE", "BatteryAssignment",
                assignmentId, request.Reason.Trim());
            await unitOfWork.SaveChangesAsync(transactionCt);
            return AssignmentDto.From(assignment);
        }, ct);
    }
}
