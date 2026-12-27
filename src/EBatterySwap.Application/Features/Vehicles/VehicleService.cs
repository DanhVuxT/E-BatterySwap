using EBatterySwap.Application.Common.Exceptions;
using EBatterySwap.Application.Common.Results;
using EBatterySwap.Application.Common.Validation;
using EBatterySwap.Application.Features.Vehicles.DTOs;
using EBatterySwap.Application.Interfaces;
using EBatterySwap.Domain.Entities;
using EBatterySwap.Domain.Enums;
using FluentValidation;
namespace EBatterySwap.Application.Features.Vehicles;
public sealed class VehicleService(IVehicleRepository vehicles, IUserRepository users, ICurrentUser currentUser, IUnitOfWork unitOfWork,
    IOperationAuditRepository audits, TimeProvider clock,
    IValidator<CreateVehicleRequest> createValidator, IValidator<UpdateVehicleRequest> updateValidator,
    IValidator<UpdateVehicleStatusRequest> statusValidator, IValidator<PageRequest> pageValidator)
{
    private async Task RequireOperator(CancellationToken ct)
    {
        var actor = await users.FindByIdAsync(currentUser.UserId, ct);
        if (actor is null || actor.Status != UserStatus.Active || !actor.Role.IsActive ||
            actor.Role.RoleCode is not ("STAFF" or "ADMIN")) throw new ForbiddenException();
    }
    public async Task<VehicleDto> GetForOperationsAsync(long id, CancellationToken ct)
    {
        await RequireOperator(ct);
        return VehicleDto.From(await vehicles.FindByIdAsync(id, ct) ?? throw new NotFoundException("Vehicle", id));
    }
    public async Task<PagedResult<VehicleDto>> ListForOperationsAsync(PageRequest request, CancellationToken ct)
    {
        await RequireOperator(ct);
        await ValidationGuard.CheckAsync(pageValidator, request, ct);
        var (items, total) = await vehicles.ListAllAsync(request.Page, request.PageSize, ct);
        return new(items.Select(VehicleDto.From).ToArray(), total, request.Page, request.PageSize);
    }
    public async Task<VehicleDto> UpdateStatusForOperationsAsync(long id, UpdateVehicleStatusRequest request, CancellationToken ct)
    {
        await RequireOperator(ct);
        await ValidationGuard.CheckAsync(statusValidator, request, ct);
        return await unitOfWork.ExecuteSerializableAsync(async transactionCt =>
        {
            var vehicle = await vehicles.FindByIdAsync(id, transactionCt) ?? throw new NotFoundException("Vehicle", id);
            if (vehicle.Status != request.Status && await vehicles.HasOpenSwapAsync(id, transactionCt))
                throw new ConflictException("Vehicle has an open swap session.");
            vehicle.Status = request.Status;
            vehicle.UpdatedAt = clock.GetUtcNow().UtcDateTime;
            audits.AddUserAction(currentUser.UserId, "UPDATE_VEHICLE_STATUS", "Vehicle", vehicle.VehicleId, request.Status.ToString());
            await unitOfWork.SaveChangesAsync(transactionCt);
            return VehicleDto.From(vehicle);
        }, ct);
    }
    public async Task<VehicleDto> GetAsync(long id, CancellationToken ct) =>
        VehicleDto.From(await vehicles.FindOwnedAsync(id, currentUser.UserId, ct) ?? throw new NotFoundException("Vehicle", id));
    public async Task<PagedResult<VehicleDto>> ListAsync(PageRequest request, CancellationToken ct)
    {
        await ValidationGuard.CheckAsync(pageValidator, request, ct);
        var (items, total) = await vehicles.ListOwnedAsync(currentUser.UserId, request.Page, request.PageSize, ct);
        return new(items.Select(VehicleDto.From).ToArray(), total, request.Page, request.PageSize);
    }
    public async Task<VehicleDto> CreateAsync(CreateVehicleRequest request, CancellationToken ct)
    {
        await ValidationGuard.CheckAsync(createValidator, request, ct);
        var plate = request.LicensePlate.Trim().ToUpperInvariant();
        if (await vehicles.PlateExistsAsync(plate, null, ct)) throw new ConflictException("License plate is already registered.");
        var vehicle = new Vehicle { UserId = currentUser.UserId, LicensePlate = plate, ModelName = request.ModelName.Trim(),
            BatteryCapacityCount = request.BatteryCapacityCount, Status = VehicleStatus.Active, CreatedAt = DateTime.UtcNow };
        vehicles.Add(vehicle);
        await unitOfWork.SaveChangesAsync(ct);
        return VehicleDto.From(vehicle);
    }
    public async Task<VehicleDto> UpdateAsync(long id, UpdateVehicleRequest request, CancellationToken ct)
    {
        await ValidationGuard.CheckAsync(updateValidator, request, ct);
        return await unitOfWork.ExecuteSerializableAsync(async transactionCt =>
        {
            var vehicle = await vehicles.FindOwnedAsync(id, currentUser.UserId, transactionCt) ?? throw new NotFoundException("Vehicle", id);
            if (await vehicles.CountActiveAssignmentsAsync(id, transactionCt) > request.BatteryCapacityCount)
                throw new ConflictException("Vehicle capacity cannot be lower than its active battery assignments.");
            if ((vehicle.BatteryCapacityCount != request.BatteryCapacityCount || vehicle.Status != request.Status)
                && await vehicles.HasOpenSwapAsync(id, transactionCt))
                throw new ConflictException("Vehicle has an open swap session.");
            var plate = request.LicensePlate.Trim().ToUpperInvariant();
            if (await vehicles.PlateExistsAsync(plate, id, transactionCt)) throw new ConflictException("License plate is already registered.");
            vehicle.LicensePlate = plate; vehicle.ModelName = request.ModelName.Trim();
            vehicle.BatteryCapacityCount = request.BatteryCapacityCount; vehicle.Status = request.Status; vehicle.UpdatedAt = DateTime.UtcNow;
            await unitOfWork.SaveChangesAsync(transactionCt);
            return VehicleDto.From(vehicle);
        }, ct);
    }
}
