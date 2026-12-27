using System.Security.Cryptography;
using EBatterySwap.Application.Interfaces;
using EBatterySwap.Domain.Entities;
using Microsoft.EntityFrameworkCore;

namespace EBatterySwap.Infrastructure.Security;

public sealed class StationKeyIssuer(IStationGatewayRepository stations, Persistence.ApplicationDbContext db,
    TimeProvider clock)
{
    public async Task<(string KeyIdentifier, string Secret)> RotateAsync(long stationId, CancellationToken ct)
    {
        if (stationId <= 0) throw new ArgumentOutOfRangeException(nameof(stationId));
        var keyId = Guid.NewGuid().ToString("N");
        var secret = Convert.ToBase64String(RandomNumberGenerator.GetBytes(32))
            .TrimEnd('=').Replace('+', '-').Replace('/', '_');
        var hash = SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(secret));
        await db.Database.CreateExecutionStrategy().ExecuteAsync(async () =>
        {
            await using var transaction = await db.Database.BeginTransactionAsync(System.Data.IsolationLevel.Serializable, ct);
            if (await stations.FindStationAsync(stationId, ct) is null)
                throw new InvalidOperationException("Station does not exist.");
            var now = clock.GetUtcNow().UtcDateTime;
            foreach (var old in await stations.FindActiveCredentialsAsync(stationId, ct)) old.RevokedAt = now;
            stations.AddCredential(new StationCredential
            {
                StationId = stationId, KeyIdentifier = keyId, SecretHash = hash, CreatedAt = now
            });
            await db.SaveChangesAsync(ct);
            await transaction.CommitAsync(ct);
        });
        return (keyId, secret);
    }
}
