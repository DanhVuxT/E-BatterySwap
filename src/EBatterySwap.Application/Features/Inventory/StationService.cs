using EBatterySwap.Application.Common.Exceptions;
using EBatterySwap.Application.Common.Results;
using EBatterySwap.Application.Common.Validation;
using EBatterySwap.Application.Common.Policy;
using EBatterySwap.Application.Interfaces;
using EBatterySwap.Domain.Entities;
using EBatterySwap.Domain.Enums;
using FluentValidation;
using Microsoft.Extensions.Options;

namespace EBatterySwap.Application.Features.Inventory;

public sealed class StationService(IInventoryRepository inventory, IUserRepository users,
    ICurrentUser currentUser, IUnitOfWork unitOfWork, IOperationAuditRepository audits, TimeProvider clock,
    IOptions<OperationalPolicyOptions> policyOptions,
    IValidator<PageRequest> pageValidator, IValidator<CreateStationRequest> createValidator,
    IValidator<UpdateStationRequest> updateValidator, IValidator<UpdateStationStatusRequest> statusValidator,
    IValidator<CreateSlotRequest> slotValidator, IValidator<UpdateSlotStatusRequest> slotStatusValidator)
{
    private async Task RequireRoleAsync(bool adminOnly, CancellationToken ct)
    {
        var actor = await users.FindByIdAsync(currentUser.UserId, ct);
        if (actor is null || actor.Status != UserStatus.Active || !actor.Role.IsActive ||
            (adminOnly ? actor.Role.RoleCode != "ADMIN" : actor.Role.RoleCode is not ("ADMIN" or "STAFF")))
            throw new ForbiddenException();
    }
    private DateTime Now => clock.GetUtcNow().UtcDateTime;
    public async Task<string> QrAsync(long id, CancellationToken ct)
    {
        await RequireRoleAsync(true, ct);
        return (await inventory.FindStationAsync(id,ct) ?? throw new NotFoundException("Station",id)).QrIdentifier;
    }
    private async Task<StationDto> ToDtoAsync(Station station, CancellationToken ct)
    {
        var count = station.OperationalStatus == StationOperationalStatus.Active &&
            station.ConnectionStatus == StationConnectionStatus.Online
            ? await inventory.CountIssueReadyAsync(station.StationId,
                Now.AddSeconds(-policyOptions.Value.TelemetryMaxAgeSeconds), policyOptions.Value, ct) : 0;
        return StationDto.From(station, count);
    }
    public async Task<PagedResult<StationDto>> ListAsync(PageRequest request, CancellationToken ct)
    {
        await ValidationGuard.CheckAsync(pageValidator, request, ct);
        StationOperationalStatus? status = null;
        if (!string.IsNullOrWhiteSpace(request.Status))
        {
            if (!Enum.GetNames<StationOperationalStatus>().Contains(request.Status.Trim(), StringComparer.OrdinalIgnoreCase) ||
                !Enum.TryParse<StationOperationalStatus>(request.Status.Trim(), true, out var parsed))
                throw new EBatterySwap.Application.Common.Exceptions.ValidationException(new Dictionary<string, string[]> { ["status"] = ["Invalid station operational status."] });
            status = parsed;
        }
        var query = request as StationQueryRequest ?? new StationQueryRequest(request.Page, request.PageSize, request.Search, request.Status);
        var errors = new Dictionary<string, string[]>();
        if (query.Latitude.HasValue != query.Longitude.HasValue || query.Latitude is double la && (!double.IsFinite(la) || la < -90 || la > 90) ||
            query.Longitude is double lo && (!double.IsFinite(lo) || lo < -180 || lo > 180)) errors["coordinates"] = ["Provide valid latitude and longitude together."];
        if (query.RadiusKm is double radius && (!double.IsFinite(radius) || radius <= 0 || radius > 20050 || !query.Latitude.HasValue)) errors["radiusKm"] = ["Radius requires coordinates and must be in (0, 20050]."];
        StationConnectionStatus? connection = null;
        if (!string.IsNullOrWhiteSpace(query.ConnectionStatus))
        {
            if (Enum.GetNames<StationConnectionStatus>().Contains(query.ConnectionStatus.Trim(), StringComparer.OrdinalIgnoreCase) &&
                Enum.TryParse<StationConnectionStatus>(query.ConnectionStatus.Trim(), true, out var parsed)) connection = parsed;
            else errors["connectionStatus"] = ["Invalid station connection status."];
        }
        if (errors.Count > 0) throw new EBatterySwap.Application.Common.Exceptions.ValidationException(errors);
        var filter = new StationListFilter(connection, query.HasReadyBatteries, query.Latitude, query.Longitude, query.RadiusKm,
            Now.AddSeconds(-policyOptions.Value.TelemetryMaxAgeSeconds), policyOptions.Value);
        var (items, total) = await inventory.ListStationsAsync(request.Page, request.PageSize, ct, request.Search, status, filter);
        var result = new List<StationDto>(items.Count);
        foreach (var station in items)
        {
            var dto = await ToDtoAsync(station, ct);
            if (query.Latitude is double latitude && query.Longitude is double longitude && station.Latitude is decimal stationLat && station.Longitude is decimal stationLon)
            {
                var rad = Math.PI / 180;
                var cosine = Math.Sin(latitude * rad) * Math.Sin((double)stationLat * rad) +
                    Math.Cos(latitude * rad) * Math.Cos((double)stationLat * rad) * Math.Cos(((double)stationLon - longitude) * rad);
                dto = dto with { DistanceKm = 6371 * Math.Acos(Math.Clamp(cosine, -1, 1)) };
            }
            result.Add(dto);
        }
        return new(result, total, request.Page, request.PageSize);
    }
    public async Task<StationDto> GetAsync(long id, CancellationToken ct) =>
        await ToDtoAsync(await inventory.FindStationAsync(id, ct) ?? throw new NotFoundException("Station", id), ct);
    public async Task<StationDto> ResolveQrAsync(string qr, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(qr) || qr.Length > 100)
            throw new EBatterySwap.Application.Common.Exceptions.ValidationException(new Dictionary<string, string[]> { ["qr"] = ["Invalid QR identifier."] });
        var station = await inventory.FindStationByQrAsync(qr.Trim(), ct)
            ?? throw new NotFoundException("Station", qr);
        return await ToDtoAsync(station, ct);
    }
    public async Task<StationDto> ResolveCodeAsync(string code, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(code) || code.Length > 50)
            throw new EBatterySwap.Application.Common.Exceptions.ValidationException(new Dictionary<string, string[]> { ["code"] = ["Invalid station code."] });
        var station = await inventory.FindStationByCodeAsync(code.Trim().ToUpperInvariant(), ct)
            ?? throw new NotFoundException("Station", code);
        return await ToDtoAsync(station, ct);
    }
    public async Task<StationDto> CreateAsync(CreateStationRequest request, CancellationToken ct)
    {
        await RequireRoleAsync(true, ct);
        await ValidationGuard.CheckAsync(createValidator, request, ct);
        var code = request.StationCode.Trim().ToUpperInvariant(); var qr = request.QrIdentifier.Trim();
        if (await inventory.StationCodeOrQrExistsAsync(code, qr, null, ct))
            throw new ConflictException("Station code or QR identifier already exists.");
        return await unitOfWork.ExecuteSerializableAsync(async transactionCt =>
        {
        var station = new Station { StationCode = code, QrIdentifier = qr, StationName = request.StationName.Trim(),
            Address = request.Address.Trim(), Latitude = request.Latitude, Longitude = request.Longitude,
            OperationalStatus = StationOperationalStatus.Inactive, ConnectionStatus = StationConnectionStatus.Offline,
            CreatedAt = Now };
            inventory.AddStation(station);
            await unitOfWork.SaveChangesAsync(transactionCt);
            audits.AddUserAction(currentUser.UserId, "CREATE_STATION", "Station", station.StationId);
            await unitOfWork.SaveChangesAsync(transactionCt);
            return await ToDtoAsync(station, transactionCt);
        }, ct);
    }
    public async Task<StationDto> UpdateAsync(long id, UpdateStationRequest request, CancellationToken ct)
    {
        await RequireRoleAsync(true, ct);
        await ValidationGuard.CheckAsync(updateValidator, request, ct);
        var station = await inventory.FindStationAsync(id, ct) ?? throw new NotFoundException("Station", id);
        station.StationName = request.StationName.Trim(); station.Address = request.Address.Trim();
        station.Latitude = request.Latitude; station.Longitude = request.Longitude;
        audits.AddUserAction(currentUser.UserId, "UPDATE_STATION", "Station", id);
        await unitOfWork.SaveChangesAsync(ct);
        return await ToDtoAsync(station, ct);
    }
    public async Task<StationDto> UpdateStatusAsync(long id, UpdateStationStatusRequest request, CancellationToken ct)
    {
        await RequireRoleAsync(false, ct);
        await ValidationGuard.CheckAsync(statusValidator, request, ct);
        return await unitOfWork.ExecuteSerializableAsync(async transactionCt =>
        {
            var station = await inventory.FindStationAsync(id, transactionCt) ?? throw new NotFoundException("Station", id);
            if (station.OperationalStatus != request.Status && await inventory.StationHasOpenSwapAsync(id, transactionCt))
                throw new ConflictException("Station has an open swap session.");
            station.OperationalStatus = request.Status;
            audits.AddUserAction(currentUser.UserId, "UPDATE_STATION_STATUS", "Station", id, request.Reason.Trim());
            await unitOfWork.SaveChangesAsync(transactionCt);
            return await ToDtoAsync(station, transactionCt);
        }, ct);
    }
    public async Task<PagedResult<SlotDto>> ListSlotsAsync(long stationId, PageRequest request, CancellationToken ct)
    {
        await RequireRoleAsync(false, ct);
        await ValidationGuard.CheckAsync(pageValidator, request, ct);
        if (await inventory.FindStationAsync(stationId, ct) is null) throw new NotFoundException("Station", stationId);
        var (items, total) = await inventory.ListSlotsAsync(stationId, request.Page, request.PageSize, ct);
        return new(items.Select(SlotDto.From).ToArray(), total, request.Page, request.PageSize);
    }
    public async Task<SlotDto> CreateSlotAsync(long stationId, CreateSlotRequest request, CancellationToken ct)
    {
        await RequireRoleAsync(true, ct);
        await ValidationGuard.CheckAsync(slotValidator, request, ct);
        if (await inventory.FindStationAsync(stationId, ct) is null) throw new NotFoundException("Station", stationId);
        if (await inventory.SlotNumberExistsAsync(stationId, request.SlotNumber, ct))
            throw new ConflictException("Slot number already exists at this station.");
        return await unitOfWork.ExecuteSerializableAsync(async transactionCt =>
        {
        var slot = new Slot { StationId = stationId, SlotNumber = request.SlotNumber,
            DoorStatus = SlotDoorStatus.Unknown, LockStatus = SlotLockStatus.Unknown,
            OperationalStatus = SlotOperationalStatus.Disabled, CreatedAt = Now };
            inventory.AddSlot(slot);
            await unitOfWork.SaveChangesAsync(transactionCt);
            audits.AddUserAction(currentUser.UserId, "CREATE_SLOT", "Slot", slot.SlotId);
            await unitOfWork.SaveChangesAsync(transactionCt);
            return SlotDto.From(slot);
        }, ct);
    }
    public async Task<SlotDto> UpdateSlotStatusAsync(long id, UpdateSlotStatusRequest request, CancellationToken ct)
    {
        await RequireRoleAsync(false, ct);
        await ValidationGuard.CheckAsync(slotStatusValidator, request, ct);
        return await unitOfWork.ExecuteSerializableAsync(async transactionCt =>
        {
            var slot = await inventory.FindSlotAsync(id, transactionCt) ?? throw new NotFoundException("Slot", id);
            if (slot.OperationalStatus != request.Status && await inventory.SlotIsBusyAsync(id, transactionCt))
                throw new ConflictException("Slot contains a battery or is reserved for an active workflow.");
            if (request.Status == SlotOperationalStatus.Available &&
                (slot.DoorStatus != SlotDoorStatus.Closed || slot.LockStatus != SlotLockStatus.Locked))
                throw new ConflictException("A closed and locked snapshot is required before enabling a slot.");
            slot.OperationalStatus = request.Status;
            audits.AddUserAction(currentUser.UserId, "UPDATE_SLOT_STATUS", "Slot", id, request.Reason.Trim());
            await unitOfWork.SaveChangesAsync(transactionCt);
            return SlotDto.From(slot);
        }, ct);
    }
}
