using FluentValidation;

namespace EBatterySwap.Application.Features.Assignments;

public sealed class ReturnToStorageValidator : AbstractValidator<ReturnToStorageRequest>
{
    public ReturnToStorageValidator() => RuleFor(x => x.Reason).NotEmpty().MaximumLength(255);
}
