namespace EBatterySwap.Domain.Entities;

public sealed class ApiRequestRecord
{
    public long ApiRequestRecordId { get; set; }
    public string ActorScope { get; set; } = string.Empty;
    public string OperationCode { get; set; } = string.Empty;
    public string IdempotencyKey { get; set; } = string.Empty;
    public string RequestHash { get; set; } = string.Empty;
    public string? ResourceType { get; set; }
    public long? ResourceId { get; set; }
    public short? ResponseStatus { get; set; }
    public string? ResponseJson { get; set; }
    public DateTime CreatedAt { get; set; }
    public DateTime ExpiresAt { get; set; }
}

public sealed class SwapItemPlan
{
    public long SwapItemId { get; set; }
    public long ExpectedReturnedBatteryId { get; set; }
    public long PlannedIssuedBatteryId { get; set; }
    public long PlannedReturnSlotId { get; set; }
    public long PlannedIssueSlotId { get; set; }
    public DateTime CreatedAt { get; set; }
}

public sealed class ResourceReservation
{
    public long ReservationId { get; set; }
    public string ResourceType { get; set; } = string.Empty;
    public long ResourceId { get; set; }
    public long? BatteryId { get; set; }
    public long? SlotId { get; set; }
    public long? VehicleId { get; set; }
    public long? StationId { get; set; }
    public string OwnerType { get; set; } = string.Empty;
    public long OwnerId { get; set; }
    public DateTime CreatedAt { get; set; }
    public DateTime? ReleasedAt { get; set; }
    public string? ReleaseReason { get; set; }
}

public sealed class StationCredential
{
    public long CredentialId { get; set; }
    public long StationId { get; set; }
    public string KeyIdentifier { get; set; } = string.Empty;
    public byte[] SecretHash { get; set; } = [];
    public DateTime CreatedAt { get; set; }
    public DateTime? RevokedAt { get; set; }
}

public sealed class CommandDelivery
{
    public long CommandId { get; set; }
    public Guid? ClaimToken { get; set; }
    public DateTime? LeaseUntil { get; set; }
    public byte AttemptCount { get; set; }
    public DateTime DeadlineAt { get; set; }
    public DateTime? LastClaimedAt { get; set; }
}

public sealed class OperationAudit
{
    public long AuditId { get; set; }
    public long? ActorUserId { get; set; }
    public long? ActorStationId { get; set; }
    public string OperationCode { get; set; } = string.Empty;
    public string EntityType { get; set; } = string.Empty;
    public long EntityId { get; set; }
    public string? Reason { get; set; }
    public string? CorrelationId { get; set; }
    public DateTime OccurredAt { get; set; }
}
