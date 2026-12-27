using EBatterySwap.Application.Common.Results;
using EBatterySwap.Application.Features.Users.DTOs;
using FluentValidation;
namespace EBatterySwap.Application.Features.Users.Validators;
public sealed class UpdateProfileValidator : AbstractValidator<UpdateProfileRequest>
{
    public UpdateProfileValidator()
    {
        RuleFor(x => x.FullName).NotEmpty().MaximumLength(150);
        RuleFor(x => x.PhoneNumber).MaximumLength(20).Matches(@"^\+?[0-9 ()-]*$").When(x => x.PhoneNumber is not null);
    }
}
public sealed class UpdateUserStatusValidator : AbstractValidator<UpdateUserStatusRequest>
{
    public UpdateUserStatusValidator() => RuleFor(x => x.Status).IsInEnum();
}
public sealed class CreateStaffValidator : AbstractValidator<CreateStaffRequest>
{
    public CreateStaffValidator()
    {
        RuleFor(x => x.Email).NotEmpty().MaximumLength(254)
            .Must(x => x is not null && new System.ComponentModel.DataAnnotations.EmailAddressAttribute().IsValid(x.Trim()));
        RuleFor(x => x.Password).NotEmpty().Length(8, 128);
        RuleFor(x => x.FullName).NotEmpty().MaximumLength(150);
        RuleFor(x => x.PhoneNumber).MaximumLength(20).Matches(@"^\+?[0-9 ()-]*$").When(x => x.PhoneNumber is not null);
    }
}
public sealed class PageRequestValidator : AbstractValidator<PageRequest>
{
    public PageRequestValidator()
    {
        RuleFor(x => x.Page).InclusiveBetween(1, 1_000_000);
        RuleFor(x => x.PageSize).InclusiveBetween(1, 100);
        RuleFor(x => x.Search).MaximumLength(100);
        RuleFor(x => x.Status).MaximumLength(30);
    }
}
