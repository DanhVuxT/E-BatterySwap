using FluentValidation;

namespace EBatterySwap.Application.Features.Charging;

public sealed class CreateChargingValidator : AbstractValidator<CreateChargingRequest>
{
    public CreateChargingValidator()
    {
        RuleFor(x => x.BatteryId).GreaterThan(0);
        RuleFor(x => x.SlotId).GreaterThan(0);
    }
}
public sealed class StopChargingValidator : AbstractValidator<StopChargingRequest>
{
    public StopChargingValidator() => RuleFor(x => x.Reason).NotEmpty().MaximumLength(255);
}
