using EBatterySwap.Application.Features.Vehicles.DTOs;
using FluentValidation;
namespace EBatterySwap.Application.Features.Vehicles.Validators;
public sealed class CreateVehicleValidator : AbstractValidator<CreateVehicleRequest>
{
    public CreateVehicleValidator()
    {
        RuleFor(x => x.LicensePlate).NotEmpty().MaximumLength(20);
        RuleFor(x => x.ModelName).NotEmpty().MaximumLength(100);
        RuleFor(x => x.BatteryCapacityCount).InclusiveBetween((byte)1, (byte)2);
    }
}
public sealed class UpdateVehicleValidator : AbstractValidator<UpdateVehicleRequest>
{
    public UpdateVehicleValidator()
    {
        RuleFor(x => x.LicensePlate).NotEmpty().MaximumLength(20);
        RuleFor(x => x.ModelName).NotEmpty().MaximumLength(100);
        RuleFor(x => x.BatteryCapacityCount).InclusiveBetween((byte)1, (byte)2);
        RuleFor(x => x.Status).IsInEnum();
    }
}
public sealed class UpdateVehicleStatusValidator : AbstractValidator<UpdateVehicleStatusRequest>
{
    public UpdateVehicleStatusValidator() => RuleFor(x => x.Status).IsInEnum();
}
