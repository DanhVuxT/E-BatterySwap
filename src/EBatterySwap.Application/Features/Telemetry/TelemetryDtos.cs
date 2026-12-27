using EBatterySwap.Domain.Entities;
using EBatterySwap.Domain.Enums;

namespace EBatterySwap.Application.Features.Telemetry;

public sealed record TelemetryDto(long TelemetryId, long BatteryId, decimal Soc, decimal? Soh,
    decimal? Temperature, DateTime MeasuredAt, DateTime ReceivedAt, TelemetrySource Source)
{
    public static TelemetryDto From(BatteryTelemetry t) => new(t.TelemetryId, t.BatteryId,
        t.Soc, t.Soh, t.Temperature, t.MeasuredAt, t.ReceivedAt, t.Source);
}
public sealed record RecordManualTelemetryRequest(decimal Soc, decimal? Soh, decimal? Temperature, DateTime MeasuredAt);
