namespace EBatterySwap.Application.Interfaces;

public interface IOperationAuditRepository
{
    void AddUserAction(long actorUserId, string operationCode, string entityType, long entityId,
        string? reason = null, string? correlationId = null);
}
