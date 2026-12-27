namespace EBatterySwap.Application.Interfaces;
public interface IUnitOfWork
{
    void ClearTracking();
    Task<int> SaveChangesAsync(CancellationToken ct);
    Task<T> ExecuteSerializableAsync<T>(Func<CancellationToken, Task<T>> action, CancellationToken ct);
}
