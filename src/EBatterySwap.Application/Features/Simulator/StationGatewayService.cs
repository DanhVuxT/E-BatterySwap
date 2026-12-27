using System.Security.Cryptography;
using System.Text;
using EBatterySwap.Application.Common.Exceptions;
using EBatterySwap.Application.Common.Policy;
using EBatterySwap.Application.Interfaces;
using EBatterySwap.Domain.Enums;
using Microsoft.Extensions.Options;

namespace EBatterySwap.Application.Features.Simulator;

public sealed record HeartbeatRequest(int Version, DateTime OccurredAt);
public sealed record HeartbeatDto(long StationId, DateTime ReceivedAt);
public sealed record SimulatorCommandDto(long CommandId, long StationId, long? SlotId,
    string CommandType, string? Payload, DateTime DeadlineAt);

public sealed class StationGatewayService(IStationGatewayRepository stations, IUnitOfWork unitOfWork,
    TimeProvider clock, IOptions<OperationalPolicyOptions> options)
{
    public async Task AuthenticateAsync(long stationId, string? keyIdentifier, string? secret, CancellationToken ct)
    {
        if (stationId <= 0 || string.IsNullOrWhiteSpace(keyIdentifier) || keyIdentifier.Length > 100 ||
            string.IsNullOrWhiteSpace(secret) || secret.Length > 200) throw new UnauthorizedException();
        var credential = await stations.FindCredentialAsync(keyIdentifier, ct);
        var digest = SHA256.HashData(Encoding.UTF8.GetBytes(secret));
        if (credential is null || credential.StationId != stationId || credential.RevokedAt is not null ||
            !CryptographicOperations.FixedTimeEquals(digest, credential.SecretHash)) throw new UnauthorizedException();
    }
    public async Task<HeartbeatDto> HeartbeatAsync(long stationId, string? keyIdentifier, string? secret,
        HeartbeatRequest request, CancellationToken ct)
    {
        await AuthenticateAsync(stationId, keyIdentifier, secret, ct);
        var now = clock.GetUtcNow().UtcDateTime;
        if (request.Version != 1 || request.OccurredAt.Kind != DateTimeKind.Utc ||
            request.OccurredAt > now.AddSeconds(options.Value.FutureClockSkewSeconds))
            throw new EBatterySwap.Application.Common.Exceptions.ValidationException(
                new Dictionary<string, string[]> { ["heartbeat"] = ["Invalid version or occurredAt timestamp."] });
        var station = await stations.FindStationAsync(stationId, ct) ?? throw new NotFoundException("Station", stationId);
        if (station.LastSeenAt is null || station.LastSeenAt < now) station.LastSeenAt = now;
        station.ConnectionStatus = StationConnectionStatus.Online;
        await unitOfWork.SaveChangesAsync(ct);
        return new HeartbeatDto(stationId, now);
    }
    public async Task<IReadOnlyList<SimulatorCommandDto>> PollCommandsAsync(long stationId,
        string? keyIdentifier, string? secret, int limit, CancellationToken ct)
    {
        await AuthenticateAsync(stationId, keyIdentifier, secret, ct);
        if (limit is < 1 or > 20)
            throw new EBatterySwap.Application.Common.Exceptions.ValidationException(
                new Dictionary<string, string[]> { ["limit"] = ["Limit must be between 1 and 20."] });
        return await unitOfWork.ExecuteSerializableAsync(async transactionCt =>
        {
            var now = clock.GetUtcNow().UtcDateTime;
            var commands = await stations.FindPollCandidatesAsync(stationId, now, limit, transactionCt);
            var result = new List<SimulatorCommandDto>(commands.Count);
            foreach (var command in commands)
            {
                if (command.CommandType is not ("UNLOCK_DOOR" or "LOCK_DOOR" or "START_CHARGING" or
                    "STOP_CHARGING" or "REQUEST_SNAPSHOT")) continue;
                var delivery = await stations.FindDeliveryAsync(command.CommandId, transactionCt);
                if (delivery is null) continue;
                delivery.AttemptCount++;
                delivery.ClaimToken = Guid.NewGuid();
                delivery.LastClaimedAt = now;
                delivery.LeaseUntil = now.AddSeconds(options.Value.CommandTimeoutSeconds);
                if (command.Status == StationCommandStatus.Pending)
                {
                    command.Status = StationCommandStatus.Sent;
                    command.SentAt = now;
                    if (command.SwapItemId is long itemId)
                    {
                        var session = await stations.FindSwapSessionByItemAsync(itemId, transactionCt);
                        if (session?.Status == SwapSessionStatus.Pending) session.Status = SwapSessionStatus.InProgress;
                    }
                }
                command.RetryCount = (byte)(delivery.AttemptCount - 1);
                result.Add(new SimulatorCommandDto(command.CommandId, stationId, command.SlotId,
                    command.CommandType, command.Payload, DateTime.SpecifyKind(delivery.DeadlineAt,DateTimeKind.Utc)));
            }
            await unitOfWork.SaveChangesAsync(transactionCt);
            return result;
        }, ct);
    }
}
