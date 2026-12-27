using EBatterySwap.Application.Common.Exceptions;
using EBatterySwap.Application.Common.Results;
using EBatterySwap.Application.Common.Validation;
using EBatterySwap.Application.Interfaces;
using EBatterySwap.Domain.Entities;
using EBatterySwap.Domain.Enums;
using FluentValidation;

namespace EBatterySwap.Application.Features.Inventory;

public sealed class BatteryService(IInventoryRepository inventory, IUserRepository users,
    ICurrentUser currentUser, IUnitOfWork unitOfWork, IOperationAuditRepository audits, TimeProvider clock,
    IValidator<PageRequest> pageValidator, IValidator<CreateBatteryRequest> createValidator,
    IValidator<UpdateBatteryStatusRequest> statusValidator, IValidator<MoveStoredBatteryRequest> moveValidator)
{
    private async Task RequireRoleAsync(bool adminOnly, CancellationToken ct)
    {
        var actor = await users.FindByIdAsync(currentUser.UserId, ct);
        if (actor is null || actor.Status != UserStatus.Active || !actor.Role.IsActive ||
            (adminOnly ? actor.Role.RoleCode != "ADMIN" : actor.Role.RoleCode is not ("ADMIN" or "STAFF")))
            throw new ForbiddenException();
    }
    public async Task<PagedResult<BatteryDto>> ListAsync(PageRequest request, CancellationToken ct)
    {
        await RequireRoleAsync(false, ct);
        await ValidationGuard.CheckAsync(pageValidator, request, ct);
        BatteryOperationalStatus? status = null;
        if (!string.IsNullOrWhiteSpace(request.Status))
        {
            if (!Enum.GetNames<BatteryOperationalStatus>().Contains(request.Status.Trim(), StringComparer.OrdinalIgnoreCase) ||
                !Enum.TryParse<BatteryOperationalStatus>(request.Status.Trim(), true, out var parsed))
                throw new EBatterySwap.Application.Common.Exceptions.ValidationException(new Dictionary<string, string[]> { ["status"] = ["Invalid battery operational status."] });
            status = parsed;
        }
        var (items, total) = await inventory.ListBatteriesAsync(request.Page, request.PageSize, ct, request.Search, status);
        return new(items.Select(BatteryDto.From).ToArray(), total, request.Page, request.PageSize);
    }
    public async Task<BatteryDto> GetAsync(long id, CancellationToken ct)
    {
        await RequireRoleAsync(false, ct);
        return BatteryDto.From(await inventory.FindBatteryAsync(id, ct) ?? throw new NotFoundException("Battery", id));
    }
    public async Task<BatteryDto> CreateAsync(CreateBatteryRequest request, CancellationToken ct)
    {
        await RequireRoleAsync(true, ct);
        await ValidationGuard.CheckAsync(createValidator, request, ct);
        var serial = request.SerialNumber.Trim().ToUpperInvariant();
        if (await inventory.BatterySerialExistsAsync(serial, ct)) throw new ConflictException("Battery serial number already exists.");
        return await unitOfWork.ExecuteSerializableAsync(async transactionCt =>
        {
        var battery = new Battery { SerialNumber = serial, OperationalStatus = BatteryOperationalStatus.Normal,
            LocationType = BatteryLocationType.Storage, CycleCount = 0, CreatedAt = clock.GetUtcNow().UtcDateTime };
            inventory.AddBattery(battery);
            await unitOfWork.SaveChangesAsync(transactionCt);
            audits.AddUserAction(currentUser.UserId, "CREATE_BATTERY", "Battery", battery.BatteryId);
            await unitOfWork.SaveChangesAsync(transactionCt);
            return BatteryDto.From(battery);
        }, ct);
    }
    public async Task<BatteryDto> UpdateStatusAsync(long id, UpdateBatteryStatusRequest request, CancellationToken ct)
    {
        await RequireRoleAsync(false, ct);
        await ValidationGuard.CheckAsync(statusValidator, request, ct);
        return await unitOfWork.ExecuteSerializableAsync(async transactionCt =>
        {
            var battery = await inventory.FindBatteryAsync(id, transactionCt) ?? throw new NotFoundException("Battery", id);
            if (battery.OperationalStatus != request.Status && await inventory.BatteryIsBusyAsync(id, transactionCt))
                throw new ConflictException("Battery has an active assignment, charge, or reservation.");
            battery.OperationalStatus = request.Status;
            audits.AddUserAction(currentUser.UserId, "UPDATE_BATTERY_STATUS", "Battery", id, request.Reason.Trim());
            await unitOfWork.SaveChangesAsync(transactionCt);
            return BatteryDto.From(battery);
        }, ct);
    }
    public async Task<BatteryDto> MoveStoredAsync(long id, MoveStoredBatteryRequest request, CancellationToken ct)
    {
        await RequireRoleAsync(false, ct);
        await ValidationGuard.CheckAsync(moveValidator, request, ct);
        if (request.Destination is not (BatteryLocationType.Storage or BatteryLocationType.Maintenance))
            throw new ConflictException("Manual movement is limited to storage and maintenance.");
        return await unitOfWork.ExecuteSerializableAsync(async transactionCt =>
        {
            var battery = await inventory.FindBatteryAsync(id, transactionCt) ?? throw new NotFoundException("Battery", id);
            if (battery.LocationType is not (BatteryLocationType.Storage or BatteryLocationType.Maintenance) ||
                await inventory.BatteryIsBusyAsync(id, transactionCt))
                throw new ConflictException("Battery cannot be moved while assigned, charging, reserved, or outside storage/maintenance.");
            battery.LocationType = request.Destination;
            if (request.Destination == BatteryLocationType.Maintenance)
                battery.OperationalStatus = BatteryOperationalStatus.Maintenance;
            audits.AddUserAction(currentUser.UserId, "MOVE_STORED_BATTERY", "Battery", id, request.Reason.Trim());
            await unitOfWork.SaveChangesAsync(transactionCt);
            return BatteryDto.From(battery);
        }, ct);
    }
}
