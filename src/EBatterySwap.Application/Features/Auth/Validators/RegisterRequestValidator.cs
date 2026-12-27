using EBatterySwap.Application.Features.Auth.DTOs;
using FluentValidation;
namespace EBatterySwap.Application.Features.Auth.Validators;
public sealed class RegisterRequestValidator : AbstractValidator<RegisterRequest>
{
    public RegisterRequestValidator()
    {
        RuleFor(x => x.Email).NotEmpty().MaximumLength(254).Must(x => x is not null && new System.ComponentModel.DataAnnotations.EmailAddressAttribute().IsValid(x.Trim())).WithMessage("A valid email is required.");
        RuleFor(x => x.Password).NotEmpty().Length(8, 128);
        RuleFor(x => x.FullName).NotEmpty().MaximumLength(150);
    }
}
