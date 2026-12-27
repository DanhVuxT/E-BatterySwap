using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using EBatterySwap.Application.Common.Exceptions;
using EBatterySwap.Application.Common.Policy;
using EBatterySwap.Application.Common.Results;
using EBatterySwap.Application.Common.Validation;
using EBatterySwap.Application.Interfaces;
using EBatterySwap.Domain.Entities;
using EBatterySwap.Domain.Enums;
using FluentValidation;
using Microsoft.Extensions.Options;
using EBatterySwap.Application.Features.Telemetry;

namespace EBatterySwap.Application.Features.Charging;

public sealed class ChargingService(IChargingRepository charging, IIdempotencyRepository requests, ITelemetryRepository telemetry,
    IUserRepository users, ICurrentUser currentUser, IUnitOfWork unitOfWork, TimeProvider clock, IOperationAuditRepository audits,
    IOptions<OperationalPolicyOptions> options, IValidator<CreateChargingRequest> createValidator,
    IValidator<StopChargingRequest> stopValidator, IValidator<PageRequest> pageValidator)
{
    public async Task<PagedResult<TelemetryDto>> TelemetryAsync(long id, PageRequest request, CancellationToken ct)
    {
        await RequireOperator(ct);
        await ValidationGuard.CheckAsync(pageValidator, request, ct);
        var session = await charging.FindSessionAsync(id, ct) ?? throw new NotFoundException("Charging session", id);
        var (items, total) = await telemetry.ListRangeAsync(session.BatteryId, session.StartedAt,
            session.EndedAt ?? clock.GetUtcNow().UtcDateTime, request.Page, request.PageSize, ct);
        return new(items.Select(TelemetryDto.From).ToArray(), total, request.Page, request.PageSize);
    }
    private async Task RequireOperator(CancellationToken ct)
    {
        var actor = await users.FindByIdAsync(currentUser.UserId, ct);
        if (actor is null || actor.Status != UserStatus.Active || !actor.Role.IsActive ||
            actor.Role.RoleCode is not ("STAFF" or "ADMIN")) throw new ForbiddenException();
    }
    public async Task<ChargingCommandDto> StartAsync(CreateChargingRequest request, string? key, CancellationToken ct)
    {
        await RequireOperator(ct); await ValidationGuard.CheckAsync(createValidator, request, ct);
        if (string.IsNullOrWhiteSpace(key) || key.Length > 100 || key.Any(char.IsWhiteSpace))
            throw new EBatterySwap.Application.Common.Exceptions.ValidationException(
                new Dictionary<string, string[]> { ["Idempotency-Key"] = ["A key of 1–100 non-space characters is required."] });
        var hash = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(JsonSerializer.Serialize(request))));
        var scope = $"USER:{currentUser.UserId}";
        return await unitOfWork.ExecuteSerializableAsync(async transactionCt =>
        {
            var existing = await requests.FindAsync(scope, "START_CHARGING", key, transactionCt);
            if (existing is not null)
            {
                if (existing.RequestHash != hash) throw new ConflictException("Idempotency key was used with a different request.");
                if (existing.ResponseJson is null) throw new ConflictException("Original request is still in progress.");
                return JsonSerializer.Deserialize<ChargingCommandDto>(existing.ResponseJson)!;
            }
            var battery = await charging.FindBatteryAsync(request.BatteryId, transactionCt)
                ?? throw new NotFoundException("Battery", request.BatteryId);
            var slot = await charging.FindSlotAsync(request.SlotId, transactionCt)
                ?? throw new NotFoundException("Slot", request.SlotId);
            var station = await charging.FindStationAsync(slot.StationId, transactionCt)
                ?? throw new NotFoundException("Station", slot.StationId);
            var now = clock.GetUtcNow().UtcDateTime; var policy = options.Value;
            if (station.OperationalStatus != StationOperationalStatus.Active ||
                station.ConnectionStatus != StationConnectionStatus.Online || station.LastSeenAt is null ||
                station.LastSeenAt < now.AddSeconds(-policy.OfflineAfterSeconds) ||
                slot.OperationalStatus != SlotOperationalStatus.Available ||
                slot.DoorStatus != SlotDoorStatus.Closed || slot.LockStatus != SlotLockStatus.Locked ||
                battery.LocationType != BatteryLocationType.Slot || battery.CurrentSlotId != slot.SlotId ||
                battery.OperationalStatus != BatteryOperationalStatus.Normal ||
                battery.Soc is null || battery.Soc >= 100 || battery.Soh is null ||
                battery.Temperature is null || battery.Temperature < policy.MinimumTemperature ||
                battery.Temperature > policy.MaximumTemperature || battery.LastTelemetryAt is null ||
                battery.LastTelemetryAt < now.AddSeconds(-policy.TelemetryMaxAgeSeconds) ||
                await charging.HasActiveAssignmentAsync(battery.BatteryId, transactionCt) ||
                await charging.HasActiveChargeAsync(battery.BatteryId, slot.SlotId, transactionCt) ||
                await charging.IsReservedAsync(battery.BatteryId, slot.SlotId, transactionCt))
                throw new ConflictException("Battery, slot or station is not eligible for charging.");
            var command = new StationCommand { StationId = station.StationId, SlotId = slot.SlotId,
                CommandType = "START_CHARGING", Payload = JsonSerializer.Serialize(new
                { version = 1, batteryId = battery.BatteryId }), Status = StationCommandStatus.Pending, CreatedAt = now };
            charging.AddCommand(command);
            await unitOfWork.SaveChangesAsync(transactionCt);
            charging.AddDelivery(new CommandDelivery { CommandId = command.CommandId,
                DeadlineAt = now.AddSeconds(policy.CommandTimeoutSeconds * (policy.MaximumCommandRedeliveries + 1)) });
            charging.AddReservation(new ResourceReservation { ResourceType = "BATTERY", ResourceId = battery.BatteryId,
                BatteryId = battery.BatteryId, OwnerType = "CHARGING", OwnerId = command.CommandId, CreatedAt = now });
            charging.AddReservation(new ResourceReservation { ResourceType = "SLOT", ResourceId = slot.SlotId,
                SlotId = slot.SlotId, OwnerType = "CHARGING", OwnerId = command.CommandId, CreatedAt = now });
            var result = new ChargingCommandDto(command.CommandId, battery.BatteryId, slot.SlotId, "START_CHARGING");
            requests.Add(new ApiRequestRecord { ActorScope = scope, OperationCode = "START_CHARGING",
                IdempotencyKey = key, RequestHash = hash, ResourceType = "COMMAND", ResourceId = command.CommandId,
                ResponseStatus = 202, ResponseJson = JsonSerializer.Serialize(result),
                CreatedAt = now, ExpiresAt = now.AddDays(7) });
            await unitOfWork.SaveChangesAsync(transactionCt);
            return result;
        }, ct);
    }
    public async Task<ChargingCommandDto> ReconcileAsync(long commandId, CancellationToken ct)
    {
        await RequireOperator(ct);
        return await unitOfWork.ExecuteSerializableAsync(async token =>
        {
            var source = await charging.FindCommandAsync(commandId, token) ?? throw new NotFoundException("Command", commandId);
            if (source.CommandType is not ("START_CHARGING" or "STOP_CHARGING") || source.SlotId is not long slotId ||
                source.Status is StationCommandStatus.Pending or StationCommandStatus.Cancelled)
                throw new ConflictException("Only a delivered charging command can be reconciled.");
            if (source.ChargingSessionId is long sessionId)
            {
                var session = await charging.FindSessionAsync(sessionId, token);
                if (session?.Status != ChargingSessionStatus.Charging) throw new ConflictException("Charging is already terminal.");
            }
            else if (source.CommandType != "START_CHARGING" || !await charging.HasOwnedReservationAsync(source.CommandId, slotId, token))
                throw new ConflictException("Charging request no longer owns this slot.");
            using var body = JsonDocument.Parse(source.Payload ?? "{}");
            var batteryId = body.RootElement.GetProperty("batteryId").GetInt64();
            var payload = JsonSerializer.Serialize(new { version = 1, chargingCommandId = commandId });
            if (await charging.FindPendingReconciliationAsync(payload, token) is { } pending)
                return new ChargingCommandDto(pending.CommandId, batteryId, slotId, "REQUEST_SNAPSHOT");
            var now = clock.GetUtcNow().UtcDateTime;
            var command = new StationCommand { StationId = source.StationId, SlotId = slotId,
                CommandType = "REQUEST_SNAPSHOT", Payload = payload, Status = StationCommandStatus.Pending, CreatedAt = now };
            charging.AddCommand(command); await unitOfWork.SaveChangesAsync(token);
            charging.AddDelivery(new CommandDelivery { CommandId = command.CommandId,
                DeadlineAt = now.AddSeconds(options.Value.CommandTimeoutSeconds * (options.Value.MaximumCommandRedeliveries + 1)) });
            audits.AddUserAction(currentUser.UserId, "RECONCILE_CHARGING", "StationCommand", commandId);
            await unitOfWork.SaveChangesAsync(token);
            return new ChargingCommandDto(command.CommandId, batteryId, slotId, "REQUEST_SNAPSHOT");
        }, ct);
    }

    public async Task<ChargingSessionDto> GetAsync(long id, CancellationToken ct)
    {
        await RequireOperator(ct);
        return ChargingSessionDto.From(await charging.FindSessionAsync(id, ct)
            ?? throw new NotFoundException("Charging session", id));
    }
    public async Task<PagedResult<ChargingSessionDto>> ListAsync(PageRequest request, CancellationToken ct)
    {
        await RequireOperator(ct); await ValidationGuard.CheckAsync(pageValidator, request, ct);
        var (items, total) = await charging.ListSessionsAsync(request.Page, request.PageSize, ct);
        return new(items.Select(ChargingSessionDto.From).ToArray(), total, request.Page, request.PageSize);
    }
    public async Task<ChargingCommandDto> StopAsync(long id, StopChargingRequest request, CancellationToken ct)
    {
        await RequireOperator(ct); await ValidationGuard.CheckAsync(stopValidator, request, ct);
        return await unitOfWork.ExecuteSerializableAsync(async transactionCt =>
        {
            var session = await charging.FindSessionAsync(id, transactionCt)
                ?? throw new NotFoundException("Charging session", id);
            if (session.Status != ChargingSessionStatus.Charging) throw new ConflictException("Charging session is not active.");
            if (await charging.FindPendingStopAsync(id, transactionCt) is { } existing)
                return new ChargingCommandDto(existing.CommandId, session.BatteryId, session.SlotId, "STOP_CHARGING");
            var slot = await charging.FindSlotAsync(session.SlotId, transactionCt)
                ?? throw new NotFoundException("Slot", session.SlotId);
            var now = clock.GetUtcNow().UtcDateTime;
            var command = new StationCommand { StationId = slot.StationId, SlotId = slot.SlotId,
                ChargingSessionId = id, CommandType = "STOP_CHARGING",
                Payload = JsonSerializer.Serialize(new { version = 1, batteryId = session.BatteryId,
                    reason = request.Reason.Trim(), outcome = "Completed" }), Status = StationCommandStatus.Pending, CreatedAt = now };
            charging.AddCommand(command);
            await unitOfWork.SaveChangesAsync(transactionCt);
            charging.AddDelivery(new CommandDelivery { CommandId = command.CommandId,
                DeadlineAt = now.AddSeconds(options.Value.CommandTimeoutSeconds *
                    (options.Value.MaximumCommandRedeliveries + 1)) });
            await unitOfWork.SaveChangesAsync(transactionCt);
            return new ChargingCommandDto(command.CommandId, session.BatteryId, session.SlotId, "STOP_CHARGING");
        }, ct);
    }
}
