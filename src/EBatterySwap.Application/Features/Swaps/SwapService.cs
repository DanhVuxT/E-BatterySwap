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

namespace EBatterySwap.Application.Features.Swaps;

public sealed class SwapService(ISwapRepository swaps, IAssignmentRepository assignments, IInventoryRepository inventory,
    IIdempotencyRepository requests, IUserRepository users, ICurrentUser currentUser,
    IUnitOfWork unitOfWork, TimeProvider clock, IOptions<OperationalPolicyOptions> options,
    IValidator<CreateSwapRequest> createValidator, IValidator<PageRequest> pageValidator)
{
    private async Task<User> ActorAsync(CancellationToken ct)
    {
        var actor = await users.FindByIdAsync(currentUser.UserId, ct);
        if (actor is null || actor.Status != UserStatus.Active || !actor.Role.IsActive) throw new ForbiddenException();
        return actor;
    }
    public async Task<SwapDto> FindByRequestAsync(string key, CancellationToken ct)
    {
        var actor = await ActorAsync(ct);
        if (actor.Role.RoleCode != "CUSTOMER") throw new ForbiddenException();
        if (string.IsNullOrWhiteSpace(key) || key.Length > 100 || key.Any(char.IsWhiteSpace))
            throw new EBatterySwap.Application.Common.Exceptions.ValidationException(
                new Dictionary<string, string[]> { ["key"] = ["A key of 1–100 non-space characters is required."] });
        var record = await requests.FindAsync($"USER:{actor.UserId}", "CREATE_SWAP", key, ct);
        if (record?.ResourceId is not long sessionId || record.ResourceType != "SWAP")
            throw new NotFoundException("Swap request", key);
        return await GetAsync(sessionId, ct);
    }
    public async Task<SwapProgressDto> ProgressAsync(long id,CancellationToken ct)
    {
        var session=await GetAsync(id,ct);
        var commands=await swaps.FindCommandsAsync(id,ct);
        var canCancel=session.Status==SwapSessionStatus.Pending && commands.All(c=>c.Status==StationCommandStatus.Pending);
        var current=session.Items.FirstOrDefault(x=>x.Status is not (SwapItemStatus.Completed or SwapItemStatus.Failed or SwapItemStatus.Cancelled));
        short? returnNumber=null,issueNumber=null;
        var plan=current is null?null:await swaps.FindPlanAsync(current.SwapItemId,ct);
        if((current?.ReturnSlotId??plan?.PlannedReturnSlotId) is long r)returnNumber=(await inventory.FindSlotAsync(r,ct))?.SlotNumber;
        if((current?.IssueSlotId??plan?.PlannedIssueSlotId) is long i)issueNumber=(await inventory.FindSlotAsync(i,ct))?.SlotNumber;
        var instruction=current?.Status switch {
            SwapItemStatus.Pending=>$"Chờ trạm mở ô nhận {returnNumber}. Chỉ đặt đúng pin trả khi cửa đã mở.",
            SwapItemStatus.ReturnConfirmed=>$"Trạm đã nhận pin trả. Đóng cửa ô nhận; chờ trạm mở ô cấp {issueNumber} để lấy pin mới.",
            SwapItemStatus.IssueConfirmed=>$"Đã xác nhận lấy pin mới. Đóng cửa ô cấp {issueNumber} và chờ trạm xác nhận khóa.",
            _=>"Kiểm tra kết quả từng viên. Nếu phiên chưa kết thúc, chờ trạm cập nhật hoặc liên hệ nhân viên."
        };
        return new(session,canCancel,returnNumber,issueNumber,instruction);
    }
    public async Task<SwapDto> CreateAsync(CreateSwapRequest request, string? key, CancellationToken ct)
    {
        var actor = await ActorAsync(ct);
        if (actor.Role.RoleCode != "CUSTOMER") throw new ForbiddenException();
        await ValidationGuard.CheckAsync(createValidator, request, ct);
        if (string.IsNullOrWhiteSpace(key) || key.Length > 100 || key.Any(char.IsWhiteSpace))
            throw new EBatterySwap.Application.Common.Exceptions.ValidationException(
                new Dictionary<string, string[]> { ["Idempotency-Key"] = ["A key of 1–100 non-space characters is required."] });
        var hash = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(JsonSerializer.Serialize(request))));
        var scope = $"USER:{actor.UserId}";
        return await unitOfWork.ExecuteSerializableAsync(async transactionCt =>
        {
            var existing = await requests.FindAsync(scope, "CREATE_SWAP", key, transactionCt);
            if (existing is not null)
            {
                if (existing.RequestHash != hash) throw new ConflictException("Idempotency key was used with a different request.");
                if (existing.ResponseJson is null) throw new ConflictException("Original request is still in progress.");
                return JsonSerializer.Deserialize<SwapDto>(existing.ResponseJson)!;
            }
            var vehicle = await assignments.FindVehicleWithOwnerAsync(request.VehicleId, transactionCt)
                ?? throw new NotFoundException("Vehicle", request.VehicleId);
            if (vehicle.UserId != actor.UserId) throw new NotFoundException("Vehicle", request.VehicleId);
            if (vehicle.Status != VehicleStatus.Active || vehicle.User.Status != UserStatus.Active)
                throw new ConflictException("Vehicle and owner must be active.");
            if (await swaps.VehicleHasOpenSessionAsync(vehicle.VehicleId, transactionCt))
                throw new ConflictException("Vehicle already has an open swap session.");
            if (request.ReturnedBatteryIds.Count > vehicle.BatteryCapacityCount)
                throw new ConflictException("Requested count exceeds vehicle capacity.");
            var station = await inventory.FindStationAsync(request.StationId, transactionCt)
                ?? throw new NotFoundException("Station", request.StationId);
            var policy = options.Value;
            var now = clock.GetUtcNow().UtcDateTime;
            if (station.OperationalStatus != StationOperationalStatus.Active ||
                station.ConnectionStatus != StationConnectionStatus.Online ||
                station.LastSeenAt is null || station.LastSeenAt < now.AddSeconds(-policy.OfflineAfterSeconds))
                throw new ConflictException("Station is not currently available.");
            if (await swaps.StationHasOpenSessionAsync(station.StationId, transactionCt))
                throw new ConflictException("Station already has an open swap session.");
            var returned = await swaps.FindReturnBatteriesAsync(request.ReturnedBatteryIds, transactionCt);
            if (returned.Count != request.ReturnedBatteryIds.Count) throw new NotFoundException("One or more batteries were not found.");
            foreach (var battery in returned)
            {
                if (battery.LocationType != BatteryLocationType.Vehicle || battery.CurrentSlotId is not null ||
                    battery.Temperature is null || battery.Temperature < policy.MinimumTemperature ||
                    battery.Temperature > policy.MaximumTemperature ||
                    battery.Soc is null || battery.Soc < 0 || battery.Soc > 100 ||
                    !await swaps.IsAssignedToVehicleAsync(battery.BatteryId, vehicle.VehicleId, transactionCt))
                    throw new ConflictException($"Battery {battery.BatteryId} is not eligible for return.");
            }
            var count = request.ReturnedBatteryIds.Count;
            var issue = await swaps.FindIssueBatteriesAsync(station.StationId, count,
                now.AddSeconds(-policy.TelemetryMaxAgeSeconds), policy, transactionCt);
            var receive = await swaps.FindEmptyReturnSlotsAsync(station.StationId, count, transactionCt);
            if (issue.Count != count || receive.Count != count)
                throw new ConflictException("Station lacks ready batteries or empty receiving slots.");
            var session = new SwapSession { VehicleId = vehicle.VehicleId, StationId = station.StationId,
                RequestedBatteryCount = (byte)count, Status = SwapSessionStatus.Pending, StartedAt = now };
            swaps.AddSession(session);
            await unitOfWork.SaveChangesAsync(transactionCt);
            var plans = new List<(SwapItem Item, SwapItemPlan Plan)>();
            for (var index = 0; index < count; index++)
            {
                var item = new SwapItem { SwapSessionId = session.SwapSessionId,
                    SequenceNumber = (byte)(index + 1), Status = SwapItemStatus.Pending, CreatedAt = now };
                swaps.AddItem(item); plans.Add((item, new SwapItemPlan
                {
                    ExpectedReturnedBatteryId = request.ReturnedBatteryIds[index],
                    PlannedIssuedBatteryId = issue[index].BatteryId,
                    PlannedReturnSlotId = receive[index].SlotId,
                    PlannedIssueSlotId = issue[index].CurrentSlotId!.Value, CreatedAt = now
                }));
            }
            await unitOfWork.SaveChangesAsync(transactionCt);
            foreach (var (item, plan) in plans) { plan.SwapItemId = item.SwapItemId; swaps.AddPlan(plan); }
            void Reserve(string type, long id, Action<ResourceReservation> setFk)
            {
                var r = new ResourceReservation { ResourceType = type, ResourceId = id,
                    OwnerType = "SWAP", OwnerId = session.SwapSessionId, CreatedAt = now };
                setFk(r); swaps.AddReservation(r);
            }
            Reserve("VEHICLE", vehicle.VehicleId, r => r.VehicleId = vehicle.VehicleId);
            Reserve("STATION", station.StationId, r => r.StationId = station.StationId);
            foreach (var (_, plan) in plans)
            {
                Reserve("BATTERY", plan.ExpectedReturnedBatteryId, r => r.BatteryId = plan.ExpectedReturnedBatteryId);
                Reserve("BATTERY", plan.PlannedIssuedBatteryId, r => r.BatteryId = plan.PlannedIssuedBatteryId);
                Reserve("SLOT", plan.PlannedReturnSlotId, r => r.SlotId = plan.PlannedReturnSlotId);
                Reserve("SLOT", plan.PlannedIssueSlotId, r => r.SlotId = plan.PlannedIssueSlotId);
            }
            var first = plans[0];
            var command = new StationCommand { StationId = station.StationId, SlotId = first.Plan.PlannedReturnSlotId,
                SwapItemId = first.Item.SwapItemId, CommandType = "UNLOCK_DOOR",
                Payload = JsonSerializer.Serialize(new { version = 1, step = "RETURN", sequenceNumber = 1 }),
                Status = StationCommandStatus.Pending, CreatedAt = now };
            swaps.AddCommand(command);
            await unitOfWork.SaveChangesAsync(transactionCt);
            swaps.AddDelivery(new CommandDelivery { CommandId = command.CommandId,
                DeadlineAt = now.AddSeconds(policy.CommandTimeoutSeconds * (policy.MaximumCommandRedeliveries + 1)) });
            var result = SwapDto.From(session);
            requests.Add(new ApiRequestRecord { ActorScope = scope, OperationCode = "CREATE_SWAP", IdempotencyKey = key,
                RequestHash = hash, ResourceType = "SWAP", ResourceId = session.SwapSessionId,
                ResponseStatus = 202, ResponseJson = JsonSerializer.Serialize(result),
                CreatedAt = now, ExpiresAt = now.AddDays(7) });
            await unitOfWork.SaveChangesAsync(transactionCt);
            return result;
        }, ct);
    }
    public async Task<SwapDto> GetAsync(long id, CancellationToken ct)
    {
        var actor = await ActorAsync(ct);
        var session = await swaps.FindSessionAsync(id, ct) ?? throw new NotFoundException("Swap", id);
        if (actor.Role.RoleCode == "CUSTOMER" && session.Vehicle.UserId != actor.UserId)
            throw new NotFoundException("Swap", id);
        if (actor.Role.RoleCode is not ("CUSTOMER" or "STAFF" or "ADMIN")) throw new ForbiddenException();
        return SwapDto.From(session);
    }
    public async Task<PagedResult<SwapDto>> ListAsync(PageRequest request, CancellationToken ct)
    {
        var actor = await ActorAsync(ct);
        await ValidationGuard.CheckAsync(pageValidator, request, ct);
        if (actor.Role.RoleCode is not ("CUSTOMER" or "STAFF" or "ADMIN")) throw new ForbiddenException();
        var owner = actor.Role.RoleCode == "CUSTOMER" ? actor.UserId : (long?)null;
        var (items, total) = await swaps.ListSessionsAsync(owner, request.Page, request.PageSize, ct);
        return new(items.Select(SwapDto.From).ToArray(), total, request.Page, request.PageSize);
    }
    public async Task<SwapDto> CancelAsync(long id, CancellationToken ct)
    {
        var actor = await ActorAsync(ct);
        if (actor.Role.RoleCode != "CUSTOMER") throw new ForbiddenException();
        return await unitOfWork.ExecuteSerializableAsync(async transactionCt =>
        {
            var session = await swaps.FindSessionAsync(id, transactionCt) ?? throw new NotFoundException("Swap", id);
            if (session.Vehicle.UserId != actor.UserId) throw new NotFoundException("Swap", id);
            if (session.Status != SwapSessionStatus.Pending) throw new ConflictException("Swap has already begun physical operations.");
            var commands = await swaps.FindCommandsAsync(id, transactionCt);
            if (commands.Any(x => x.Status != StationCommandStatus.Pending))
                throw new ConflictException("A physical command has already been sent.");
            var now = clock.GetUtcNow().UtcDateTime;
            foreach (var command in commands) { command.Status = StationCommandStatus.Cancelled; command.CompletedAt = now; }
            foreach (var item in session.Items) item.Status = SwapItemStatus.Cancelled;
            foreach (var reservation in await swaps.FindActiveReservationsAsync(id, transactionCt))
            { reservation.ReleasedAt = now; reservation.ReleaseReason = "Cancelled before command delivery"; }
            session.Status = SwapSessionStatus.Cancelled; session.EndedAt = now;
            await unitOfWork.SaveChangesAsync(transactionCt);
            return SwapDto.From(session);
        }, ct);
    }
    public async Task<ReconcileDto> RequestReconciliationAsync(long id, CancellationToken ct)
    {
        var actor = await ActorAsync(ct);
        if (actor.Role.RoleCode is not ("STAFF" or "ADMIN")) throw new ForbiddenException();
        return await unitOfWork.ExecuteSerializableAsync(async transactionCt =>
        {
            var session = await swaps.FindSessionAsync(id, transactionCt) ?? throw new NotFoundException("Swap", id);
            if (session.EndedAt is not null) throw new ConflictException("Swap is already closed.");
            var commands = await swaps.FindCommandsAsync(id, transactionCt);
            if (session.FailureReason is null && !commands.Any(x =>
                x.Status is StationCommandStatus.Timeout or StationCommandStatus.Failed))
                throw new ConflictException("Swap does not currently require reconciliation.");
            var unfinished = session.Items.OrderBy(x => x.SequenceNumber).FirstOrDefault(x =>
                x.Status is not (SwapItemStatus.Completed or SwapItemStatus.Failed or SwapItemStatus.Cancelled));
            if (unfinished is null) throw new ConflictException("No unfinished swap item requires reconciliation.");
            var itemId = unfinished.SwapItemId;
            // A previous snapshot can predate a lock timeout or a physical repair.
            // Only coalesce in-flight requests for the current battery.
            var existing = commands
                .Where(x => x.SwapItemId == itemId && x.CommandType == "REQUEST_SNAPSHOT" &&
                    x.Status is StationCommandStatus.Pending or StationCommandStatus.Sent or StationCommandStatus.Acknowledged)
                .OrderByDescending(x => x.CommandId).FirstOrDefault();
            if (existing is not null) return new ReconcileDto(id, existing.CommandId, existing.Status.ToString());
            var now = clock.GetUtcNow().UtcDateTime;
            var command = new StationCommand { StationId = session.StationId,
                SwapItemId = itemId, CommandType = "REQUEST_SNAPSHOT",
                Payload = JsonSerializer.Serialize(new { version = 1, swapSessionId = id }),
                Status = StationCommandStatus.Pending, CreatedAt = now };
            swaps.AddCommand(command);
            await unitOfWork.SaveChangesAsync(transactionCt);
            swaps.AddDelivery(new CommandDelivery { CommandId = command.CommandId,
                DeadlineAt = now.AddSeconds(options.Value.CommandTimeoutSeconds *
                    (options.Value.MaximumCommandRedeliveries + 1)) });
            await unitOfWork.SaveChangesAsync(transactionCt);
            return new ReconcileDto(id, command.CommandId, "Pending");
        }, ct);
    }
}
