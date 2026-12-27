using FluentValidation;

namespace EBatterySwap.Application.Features.Swaps;

public sealed class CreateSwapValidator : AbstractValidator<CreateSwapRequest>
{
    public CreateSwapValidator()
    {
        RuleFor(x => x.VehicleId).GreaterThan(0);
        RuleFor(x => x.StationId).GreaterThan(0);
        RuleFor(x => x.ReturnedBatteryIds).NotNull().Must(x => x is { Count: >= 1 and <= 2 });
        RuleFor(x => x.ReturnedBatteryIds).Must(x => x is not null && x.All(id => id > 0) &&
            x.Distinct().Count() == x.Count).When(x => x.ReturnedBatteryIds is { Count: > 0 });
    }
}
