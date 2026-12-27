using FluentValidation;

namespace EBatterySwap.Application.Features.Inventory;

public sealed class CreateStationValidator : AbstractValidator<CreateStationRequest>
{
    public CreateStationValidator()
    {
        RuleFor(x => x.StationCode).NotEmpty().MaximumLength(30);
        RuleFor(x => x.StationName).NotEmpty().MaximumLength(150);
        RuleFor(x => x.Address).NotEmpty().MaximumLength(255);
        RuleFor(x => x.QrIdentifier).NotEmpty().MaximumLength(100);
        RuleFor(x => x.Latitude).InclusiveBetween(-90, 90).When(x => x.Latitude.HasValue);
        RuleFor(x => x.Longitude).InclusiveBetween(-180, 180).When(x => x.Longitude.HasValue);
    }
}
public sealed class UpdateStationValidator : AbstractValidator<UpdateStationRequest>
{
    public UpdateStationValidator()
    {
        RuleFor(x => x.StationName).NotEmpty().MaximumLength(150);
        RuleFor(x => x.Address).NotEmpty().MaximumLength(255);
        RuleFor(x => x.Latitude).InclusiveBetween(-90, 90).When(x => x.Latitude.HasValue);
        RuleFor(x => x.Longitude).InclusiveBetween(-180, 180).When(x => x.Longitude.HasValue);
    }
}
public sealed class CreateSlotValidator : AbstractValidator<CreateSlotRequest>
{
    public CreateSlotValidator() => RuleFor(x => x.SlotNumber).GreaterThan((short)0);
}
public sealed class CreateBatteryValidator : AbstractValidator<CreateBatteryRequest>
{
    public CreateBatteryValidator() => RuleFor(x => x.SerialNumber).NotEmpty().MaximumLength(100);
}
public sealed class UpdateStationStatusValidator : AbstractValidator<UpdateStationStatusRequest>
{
    public UpdateStationStatusValidator()
    {
        RuleFor(x => x.Status).IsInEnum(); RuleFor(x => x.Reason).NotEmpty().MaximumLength(255);
    }
}
public sealed class UpdateSlotStatusValidator : AbstractValidator<UpdateSlotStatusRequest>
{
    public UpdateSlotStatusValidator()
    {
        RuleFor(x => x.Status).IsInEnum(); RuleFor(x => x.Reason).NotEmpty().MaximumLength(255);
    }
}
public sealed class UpdateBatteryStatusValidator : AbstractValidator<UpdateBatteryStatusRequest>
{
    public UpdateBatteryStatusValidator()
    {
        RuleFor(x => x.Status).IsInEnum(); RuleFor(x => x.Reason).NotEmpty().MaximumLength(255);
    }
}
public sealed class MoveStoredBatteryValidator : AbstractValidator<MoveStoredBatteryRequest>
{
    public MoveStoredBatteryValidator()
    {
        RuleFor(x => x.Destination).IsInEnum(); RuleFor(x => x.Reason).NotEmpty().MaximumLength(255);
    }
}
