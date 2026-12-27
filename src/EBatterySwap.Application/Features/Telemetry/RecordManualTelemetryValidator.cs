using FluentValidation;

namespace EBatterySwap.Application.Features.Telemetry;

public sealed class RecordManualTelemetryValidator : AbstractValidator<RecordManualTelemetryRequest>
{
    public RecordManualTelemetryValidator()
    {
        RuleFor(x => x.Soc).InclusiveBetween(0, 100).Must(x => decimal.Round(x, 2) == x);
        RuleFor(x => x.Soh).InclusiveBetween(0, 100).Must(x => !x.HasValue || decimal.Round(x.Value, 2) == x.Value)
            .When(x => x.Soh.HasValue);
        RuleFor(x => x.Temperature).InclusiveBetween(-100, 150)
            .Must(x => !x.HasValue || decimal.Round(x.Value, 2) == x.Value).When(x => x.Temperature.HasValue);
        RuleFor(x => x.MeasuredAt).Must(x => x.Kind == DateTimeKind.Utc)
            .WithMessage("measuredAt must be UTC.");
    }
}
