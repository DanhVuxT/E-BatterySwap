namespace EBatterySwap.Domain.Entities;
public sealed class AccountChallenge
{
    public Guid Id { get; set; }
    public long UserId { get; set; }
    public string Purpose { get; set; } = "";
    public string Digest { get; set; } = "";
    public DateTime CreatedAt { get; set; }
    public DateTime ExpiresAt { get; set; }
    public DateTime? ConsumedAt { get; set; }
    public DateTime? SucceededAt { get; set; }
    public int Attempts { get; set; }
}
public sealed class AccountMail
{
    public Guid Id { get; set; }
    public Guid ChallengeId { get; set; }
    public string Recipient { get; set; } = "";
    public string ProtectedBody { get; set; } = "";
    public DateTime CreatedAt { get; set; }
    public DateTime NextAttemptAt { get; set; }
    public DateTime? SentAt { get; set; }
    public int Attempts { get; set; }
}
public sealed class RevokedSession
{
    public string Id { get; set; } = "";
    public DateTime ExpiresAt { get; set; }
}
