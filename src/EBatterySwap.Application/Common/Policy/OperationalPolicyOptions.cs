namespace EBatterySwap.Application.Common.Policy;

public sealed class OperationalPolicyOptions
{
    public const string SectionName = "OperationalPolicy";
    public decimal MinimumIssueSoc { get; set; } = 80;
    public decimal MinimumIssueSoh { get; set; } = 80;
    public decimal MinimumTemperature { get; set; } = 0;
    public decimal MaximumTemperature { get; set; } = 45;
    public int TelemetryMaxAgeSeconds { get; set; } = 120;
    public int FutureClockSkewSeconds { get; set; } = 5;
    public int CommandTimeoutSeconds { get; set; } = 30;
    public int CustomerActionTimeoutSeconds { get; set; } = 120;
    public int HeartbeatSeconds { get; set; } = 15;
    public int OfflineAfterSeconds { get; set; } = 45;
    public int MaximumCommandRedeliveries { get; set; } = 2;
    public int MaximumEventBatchSize { get; set; } = 100;
    public int MaximumEventRequestBytes { get; set; } = 262144;

    public bool IsValid() =>
        MinimumIssueSoc is >= 0 and <= 100 && MinimumIssueSoh is >= 0 and <= 100 &&
        MinimumTemperature >= -100 && MaximumTemperature <= 150 && MinimumTemperature < MaximumTemperature &&
        TelemetryMaxAgeSeconds > 0 && FutureClockSkewSeconds >= 0 &&
        CommandTimeoutSeconds > 0 && CustomerActionTimeoutSeconds > CommandTimeoutSeconds &&
        HeartbeatSeconds > 0 && OfflineAfterSeconds > HeartbeatSeconds &&
        MaximumCommandRedeliveries is >= 0 and <= 10 &&
        MaximumEventBatchSize is >= 1 and <= 100 && MaximumEventRequestBytes is >= 1024 and <= 262144;
}
