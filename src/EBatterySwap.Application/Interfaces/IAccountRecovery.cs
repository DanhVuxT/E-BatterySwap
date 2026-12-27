namespace EBatterySwap.Application.Interfaces;
public interface IAccountRecovery
{
    Task QueueVerificationForNewUserAsync(long userId, CancellationToken ct);
    Task SendAsync(string email, string purpose, CancellationToken ct);
    Task<bool> ConfirmAsync(string email, string code, string purpose, string? newPassword, CancellationToken ct);
    Task<bool> IsVerifiedAsync(long userId, CancellationToken ct);
    Task RevokeAsync(string jti, DateTime expiresAt, CancellationToken ct);
    Task<bool> IsRevokedAsync(string jti, CancellationToken ct);
}
