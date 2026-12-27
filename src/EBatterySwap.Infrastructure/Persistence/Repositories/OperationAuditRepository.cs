using EBatterySwap.Application.Interfaces;
using EBatterySwap.Domain.Entities;

namespace EBatterySwap.Infrastructure.Persistence.Repositories;

public sealed class OperationAuditRepository(ApplicationDbContext db, TimeProvider clock) : IOperationAuditRepository
{
    public void AddUserAction(long actorUserId, string operationCode, string entityType, long entityId,
        string? reason = null, string? correlationId = null) =>
        db.OperationAudits.Add(new OperationAudit
        {
            ActorUserId = actorUserId, OperationCode = operationCode, EntityType = entityType,
            EntityId = entityId, Reason = reason, CorrelationId = correlationId,
            OccurredAt = clock.GetUtcNow().UtcDateTime
        });
}
