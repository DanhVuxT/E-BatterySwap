using FluentValidation;

namespace EBatterySwap.Application.Features.Assignments;

public sealed class CreateHandoverValidator : AbstractValidator<CreateHandoverRequest>
{
    public CreateHandoverValidator()
    {
        RuleFor(x => x.VehicleId).GreaterThan(0);
        RuleFor(x => x.BatteryIds).NotNull().Must(x => x is { Count: >= 1 and <= 2 });
        RuleFor(x => x.BatteryIds).Must(x => x is not null && x.All(id => id > 0) && x.Distinct().Count() == x.Count)
            .When(x => x.BatteryIds is { Count: > 0 });
    }
}
