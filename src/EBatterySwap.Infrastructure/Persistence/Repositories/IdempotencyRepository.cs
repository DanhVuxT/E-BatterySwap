using EBatterySwap.Application.Interfaces;
using EBatterySwap.Domain.Entities;
using Microsoft.EntityFrameworkCore;

namespace EBatterySwap.Infrastructure.Persistence.Repositories;

public sealed class IdempotencyRepository(ApplicationDbContext db) : IIdempotencyRepository
{
    public Task<ApiRequestRecord?> FindAsync(string scope, string operation, string key, CancellationToken ct) =>
        db.ApiRequestRecords.SingleOrDefaultAsync(x => x.ActorScope == scope &&
            x.OperationCode == operation && x.IdempotencyKey == key, ct);
    public void Add(ApiRequestRecord record) => db.ApiRequestRecords.Add(record);
}
