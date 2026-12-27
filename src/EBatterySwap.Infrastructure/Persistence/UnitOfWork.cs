using EBatterySwap.Application.Common.Exceptions;
using EBatterySwap.Application.Interfaces;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
namespace EBatterySwap.Infrastructure.Persistence;
public sealed class UnitOfWork(ApplicationDbContext db) : IUnitOfWork
{
    public void ClearTracking() => db.ChangeTracker.Clear();
    public Task<T> ExecuteSerializableAsync<T>(Func<CancellationToken, Task<T>> action, CancellationToken ct) =>
        db.Database.CreateExecutionStrategy().ExecuteAsync(async () =>
        {
            // Callbacks load/create their entities inside each attempt. Never replay stale tracked state.
            db.ChangeTracker.Clear();
            await using var transaction = await db.Database.BeginTransactionAsync(System.Data.IsolationLevel.Serializable, ct);
            var result = await action(ct);
            await transaction.CommitAsync(ct);
            return result;
        });

    public async Task<int> SaveChangesAsync(CancellationToken ct)
    {
        try { return await db.SaveChangesAsync(ct); }
        catch (DbUpdateConcurrencyException) { throw new ConflictException("Resource was changed by another request."); }
        catch (DbUpdateException ex) when (ex.InnerException is SqlException sql &&
            (sql.Number == 2601 || sql.Number == 2627) &&
            (sql.Message.Contains("UX_ResourceReservation_ActiveResource", StringComparison.Ordinal) ||
             sql.Message.Contains("UX_SwapSession_OneOpenPerStation", StringComparison.Ordinal)))
        {
            throw new ConflictException("Resource is already reserved by another operation.");
        }
        catch (DbUpdateException ex) when (ex.InnerException is SqlException sql &&
            (sql.Number == 2601 || sql.Number == 2627) &&
            (sql.Message.Contains("UQ_Users_Email", StringComparison.Ordinal) ||
             sql.Message.Contains("UQ_Vehicle_LicensePlate", StringComparison.Ordinal) ||
             sql.Message.Contains("UQ_StationEvent_Station_EventIdentifier", StringComparison.Ordinal)))
        {
            throw new ConflictException("Email or license plate is already registered.");
        }
    }
}
