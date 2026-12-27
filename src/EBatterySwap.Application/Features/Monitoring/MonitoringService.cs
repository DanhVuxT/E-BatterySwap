using EBatterySwap.Application.Common.Exceptions;
using EBatterySwap.Application.Common.Policy;
using EBatterySwap.Application.Common.Results;
using EBatterySwap.Application.Common.Validation;
using EBatterySwap.Application.Interfaces;
using EBatterySwap.Domain.Entities;
using EBatterySwap.Domain.Enums;
using FluentValidation;
using Microsoft.Extensions.Options;

namespace EBatterySwap.Application.Features.Monitoring;

public sealed class MonitoringService(IMonitoringRepository monitoring, IUserRepository users,
    ICurrentUser currentUser, IOperationAuditRepository audits, IUnitOfWork unitOfWork,
    TimeProvider clock, IOptions<OperationalPolicyOptions> policy,
    IValidator<PageRequest> pageValidator)
{
    private async Task RequireOperator(CancellationToken ct)
    {
        var actor = await users.FindByIdAsync(currentUser.UserId, ct);
        if (actor is null || actor.Status != UserStatus.Active || !actor.Role.IsActive ||
            actor.Role.RoleCode is not ("STAFF" or "ADMIN")) throw new ForbiddenException();
    }
    public async Task<PagedResult<CommandDto>> CommandsAsync(long? stationId, PageRequest page, CancellationToken ct)
    {
        await RequireOperator(ct); await ValidationGuard.CheckAsync(pageValidator, page, ct);
        var (items, total) = await monitoring.ListCommandsAsync(stationId, page.Page, page.PageSize, ct);
        return new(items.Select(CommandDto.From).ToArray(), total, page.Page, page.PageSize);
    }
    public async Task<CommandDto> CommandAsync(long id, CancellationToken ct)
    {
        await RequireOperator(ct);
        return CommandDto.From(await monitoring.FindCommandAsync(id, ct) ?? throw new NotFoundException("Command", id));
    }
    public async Task<CommandDto> RetrySnapshotAsync(long id, CancellationToken ct)
    {
        await RequireOperator(ct);
        return await unitOfWork.ExecuteSerializableAsync(async transactionCt =>
        {
            var command = await monitoring.FindCommandAsync(id, transactionCt) ?? throw new NotFoundException("Command", id);
            if (command.CommandType != "REQUEST_SNAPSHOT" ||
                command.Status is not (StationCommandStatus.Failed or StationCommandStatus.Timeout))
                throw new ConflictException("Only a failed snapshot request can be retried without reconciliation.");
            var delivery = await monitoring.FindDeliveryAsync(id, transactionCt)
                ?? throw new ConflictException("Command delivery record is missing.");
            var now = clock.GetUtcNow().UtcDateTime;
            command.Status = StationCommandStatus.Pending; command.CompletedAt = null; command.RetryCount = 0;
            delivery.ClaimToken = null; delivery.LeaseUntil = null; delivery.AttemptCount = 0;
            delivery.DeadlineAt = now.AddSeconds(policy.Value.CommandTimeoutSeconds *
                (policy.Value.MaximumCommandRedeliveries + 1));
            audits.AddUserAction(currentUser.UserId, "RETRY_SNAPSHOT", "StationCommand", id);
            await unitOfWork.SaveChangesAsync(transactionCt);
            return CommandDto.From(command);
        }, ct);
    }
    public async Task<PagedResult<EventDto>> EventsAsync(long? stationId, PageRequest page, CancellationToken ct)
    {
        await RequireOperator(ct); await ValidationGuard.CheckAsync(pageValidator, page, ct);
        var (items, total) = await monitoring.ListEventsAsync(stationId, page.Page, page.PageSize, ct);
        return new(items.Select(EventDto.From).ToArray(), total, page.Page, page.PageSize);
    }
    public async Task<EventDto> EventAsync(long id, CancellationToken ct)
    {
        await RequireOperator(ct);
        return EventDto.From(await monitoring.FindEventAsync(id, ct) ?? throw new NotFoundException("Event", id));
    }
    public async Task<PagedResult<AlertDto>> AlertsAsync(long? stationId, PageRequest page, CancellationToken ct)
    {
        await RequireOperator(ct); await ValidationGuard.CheckAsync(pageValidator, page, ct);
        var (items, total) = await monitoring.ListAlertsAsync(stationId, page.Page, page.PageSize, ct);
        return new(items.Select(AlertDto.From).ToArray(), total, page.Page, page.PageSize);
    }
    public async Task<AlertDto> AlertAsync(long id, CancellationToken ct)
    {
        await RequireOperator(ct);
        return AlertDto.From(await monitoring.FindAlertAsync(id, ct) ?? throw new NotFoundException("Alert", id));
    }
    public async Task<AlertDto> AcknowledgeAsync(long id, AlertActionRequest request, CancellationToken ct)
    {
        await RequireOperator(ct);
        return await ChangeAlertAsync(id, request, false, ct);
    }
    public async Task<AlertDto> ResolveAsync(long id, AlertActionRequest request, CancellationToken ct)
    {
        await RequireOperator(ct);
        return await ChangeAlertAsync(id, request, true, ct);
    }
    private Task<AlertDto> ChangeAlertAsync(long id, AlertActionRequest request, bool resolve, CancellationToken ct) =>
        unitOfWork.ExecuteSerializableAsync(async transactionCt =>
        {
            var alert = await monitoring.FindAlertAsync(id, transactionCt) ?? throw new NotFoundException("Alert", id);
            if ((!resolve && alert.Status != AlertStatus.Open) ||
                (resolve && alert.Status == AlertStatus.Resolved)) return AlertDto.From(alert);
            if (resolve && alert.Status != AlertStatus.Acknowledged)
                throw new ConflictException("Alert must be acknowledged before resolution.");
            byte[] expected;
            try { expected = Convert.FromBase64String(request.Version?.Trim('"') ?? ""); }
            catch { throw new EBatterySwap.Application.Common.Exceptions.ValidationException(
                new Dictionary<string, string[]> { ["version"] = ["Valid alert version is required."] }); }
            if (expected.Length != 8)
                throw new EBatterySwap.Application.Common.Exceptions.ValidationException(
                    new Dictionary<string, string[]> { ["version"] = ["Valid alert version is required."] });
            if (!expected.AsSpan().SequenceEqual(alert.RowVersion))
                throw new ConflictException("Alert was changed by another operator.");
            var now = clock.GetUtcNow().UtcDateTime;
            if (resolve)
            {
                alert.Status = AlertStatus.Resolved; alert.ResolvedAt = now;
                alert.ResolvedByUserId = currentUser.UserId;
            }
            else
            {
                alert.Status = AlertStatus.Acknowledged; alert.AcknowledgedAt = now;
                alert.AcknowledgedByUserId = currentUser.UserId;
            }
            audits.AddUserAction(currentUser.UserId, resolve ? "RESOLVE_ALERT" : "ACK_ALERT",
                "Alert", id, request.Reason?.Trim());
            await unitOfWork.SaveChangesAsync(transactionCt);
            return AlertDto.From(alert);
        }, ct);
    public async Task<DashboardDto> DashboardAsync(CancellationToken ct)
    {
        await RequireOperator(ct);
        var now = clock.GetUtcNow().UtcDateTime;
        var counts = await monitoring.SummaryAsync(ct);
        var ready = await monitoring.CountReadyBatteriesAsync(
            now.AddSeconds(-policy.Value.TelemetryMaxAgeSeconds), policy.Value, ct);
        return new DashboardDto(now, counts.Online, counts.Offline, ready,
            counts.OpenSwaps, counts.ActiveCharges, counts.UnresolvedAlerts);
    }
}
