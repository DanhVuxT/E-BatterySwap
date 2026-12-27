using EBatterySwap.Application.Features.Auth.DTOs;
using FluentValidation;
namespace EBatterySwap.Application.Features.Auth.Validators;
public sealed class LoginRequestValidator : AbstractValidator<LoginRequest>
{
    public LoginRequestValidator()
    {
        RuleFor(x => x.Email).NotEmpty().MaximumLength(254);
        RuleFor(x => x.Password).NotEmpty().MaximumLength(128);
    }
}
