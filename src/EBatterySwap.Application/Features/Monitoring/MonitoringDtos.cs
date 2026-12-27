using EBatterySwap.Domain.Entities;
using EBatterySwap.Domain.Enums;

namespace EBatterySwap.Application.Features.Monitoring;

public sealed record CommandDto(long CommandId, long StationId, long? SlotId, long? SwapItemId,
    long? ChargingSessionId, string CommandType, StationCommandStatus Status,
    DateTime CreatedAt, DateTime? SentAt, DateTime? CompletedAt, byte RetryCount)
{
    public static CommandDto From(StationCommand c) => new(c.CommandId, c.StationId, c.SlotId,
        c.SwapItemId, c.ChargingSessionId, c.CommandType, c.Status, c.CreatedAt,
        c.SentAt, c.CompletedAt, c.RetryCount);
}
public sealed record EventDto(long EventId, long StationId, string EventIdentifier, string EventType,
    long? CommandId, long? SlotId, long? BatteryId, DateTime OccurredAt, DateTime ReceivedAt,
    EventProcessingStatus ProcessingStatus, DateTime? ProcessedAt, string? ProcessingError)
{
    public static EventDto From(StationEvent e) => new(e.EventId, e.StationId, e.EventIdentifier,
        e.EventType, e.CommandId, e.SlotId, e.BatteryId, e.OccurredAt, e.ReceivedAt,
        e.ProcessingStatus, e.ProcessedAt, e.ProcessingError);
}
public sealed record AlertDto(long AlertId, long StationId, long? EventId, string AlertType,
    AlertSeverity Severity, string Title, string? Description, AlertStatus Status, DateTime CreatedAt,
    DateTime? AcknowledgedAt, long? AcknowledgedByUserId, DateTime? ResolvedAt,
    long? ResolvedByUserId, string Version)
{
    public static AlertDto From(Alert a) => new(a.AlertId, a.StationId, a.EventId, a.AlertType,
        a.Severity, a.Title, a.Description, a.Status, a.CreatedAt, a.AcknowledgedAt,
        a.AcknowledgedByUserId, a.ResolvedAt, a.ResolvedByUserId,
        Convert.ToBase64String(a.RowVersion));
}
public sealed record AlertActionRequest(string Version, string? Reason);
public sealed record DashboardDto(DateTime SnapshotAt, int StationsOnline, int StationsOffline,
    int ReadyBatteries, int OpenSwaps, int ActiveCharges, int UnresolvedAlerts);
