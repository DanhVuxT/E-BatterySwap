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

namespace EBatterySwap.Application.Features.Telemetry;

public sealed class TelemetryService(ITelemetryRepository telemetry, IUserRepository users,
    ICurrentUser currentUser, IIdempotencyRepository requests, IUnitOfWork unitOfWork,
    IOperationAuditRepository audits, TimeProvider clock, IOptions<OperationalPolicyOptions> options,
    IValidator<PageRequest> pageValidator, IValidator<RecordManualTelemetryRequest> manualValidator)
{
    private async Task RequireOperator(CancellationToken ct)
    {
        var actor = await users.FindByIdAsync(currentUser.UserId, ct);
        if (actor is null || actor.Status != UserStatus.Active || !actor.Role.IsActive ||
            actor.Role.RoleCode is not ("STAFF" or "ADMIN")) throw new ForbiddenException();
    }
    public async Task<PagedResult<TelemetryDto>> ListAsync(long batteryId, PageRequest request, CancellationToken ct)
    {
        await RequireOperator(ct); await ValidationGuard.CheckAsync(pageValidator, request, ct);
        if (await telemetry.FindBatteryAsync(batteryId, ct) is null) throw new NotFoundException("Battery", batteryId);
        var (items, total) = await telemetry.ListAsync(batteryId, request.Page, request.PageSize, ct);
        return new(items.Select(TelemetryDto.From).ToArray(), total, request.Page, request.PageSize);
    }
    public async Task<TelemetryDto> LatestAsync(long batteryId, CancellationToken ct)
    {
        await RequireOperator(ct);
        if (await telemetry.FindBatteryAsync(batteryId, ct) is null) throw new NotFoundException("Battery", batteryId);
        return TelemetryDto.From(await telemetry.LatestAsync(batteryId, ct)
            ?? throw new NotFoundException("Telemetry for battery", batteryId));
    }
    public async Task<TelemetryDto> RecordManualAsync(long batteryId, RecordManualTelemetryRequest request,
        string? key, CancellationToken ct)
    {
        await RequireOperator(ct); await ValidationGuard.CheckAsync(manualValidator, request, ct);
        if (string.IsNullOrWhiteSpace(key) || key.Length > 100 || key.Any(char.IsWhiteSpace))
            throw new EBatterySwap.Application.Common.Exceptions.ValidationException(
                new Dictionary<string, string[]> { ["Idempotency-Key"] = ["A key of 1–100 non-space characters is required."] });
        var now = clock.GetUtcNow().UtcDateTime;
        if (request.MeasuredAt > now.AddSeconds(options.Value.FutureClockSkewSeconds))
            throw new EBatterySwap.Application.Common.Exceptions.ValidationException(
                new Dictionary<string, string[]> { ["measuredAt"] = ["Measurement is in the future."] });
        var hashInput = JsonSerializer.Serialize(new { batteryId, request.Soc, request.Soh, request.Temperature, request.MeasuredAt });
        var hash = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(hashInput)));
        var scope = $"USER:{currentUser.UserId}";
        return await unitOfWork.ExecuteSerializableAsync(async transactionCt =>
        {
            var existing = await requests.FindAsync(scope, "MANUAL_TELEMETRY", key, transactionCt);
            if (existing is not null)
            {
                if (existing.RequestHash != hash) throw new ConflictException("Idempotency key was used with a different request.");
                if (existing.ResponseJson is null) throw new ConflictException("Original request is still in progress.");
                return JsonSerializer.Deserialize<TelemetryDto>(existing.ResponseJson)!;
            }
            var battery = await telemetry.FindBatteryAsync(batteryId, transactionCt) ?? throw new NotFoundException("Battery", batteryId);
            var measurement = new BatteryTelemetry { BatteryId = batteryId, Soc = request.Soc,
                Soh = request.Soh, Temperature = request.Temperature, MeasuredAt = request.MeasuredAt,
                ReceivedAt = now, Source = TelemetrySource.Manual };
            telemetry.Add(measurement);
            if (battery.LastTelemetryAt is null || request.MeasuredAt > battery.LastTelemetryAt)
            {
                battery.Soc = request.Soc; battery.Soh = request.Soh;
                battery.Temperature = request.Temperature; battery.LastTelemetryAt = request.MeasuredAt;
            }
            await unitOfWork.SaveChangesAsync(transactionCt);
            var result = TelemetryDto.From(measurement);
            requests.Add(new ApiRequestRecord { ActorScope = scope, OperationCode = "MANUAL_TELEMETRY",
                IdempotencyKey = key, RequestHash = hash, ResourceType = "TELEMETRY",
                ResourceId = measurement.TelemetryId, ResponseStatus = 201,
                ResponseJson = JsonSerializer.Serialize(result), CreatedAt = now, ExpiresAt = now.AddDays(7) });
            audits.AddUserAction(currentUser.UserId, "MANUAL_TELEMETRY", "Battery", batteryId,
                correlationId: key);
            await unitOfWork.SaveChangesAsync(transactionCt);
            return result;
        }, ct);
    }
}
