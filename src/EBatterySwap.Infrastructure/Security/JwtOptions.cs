namespace EBatterySwap.Infrastructure.Security;
public sealed class JwtOptions
{
    public string Issuer { get; set; } = "EBatterySwap";
    public string Audience { get; set; } = "EBatterySwap.Clients";
    public string SigningKey { get; set; } = "";
    public int LifetimeMinutes { get; set; } = 30;
}
