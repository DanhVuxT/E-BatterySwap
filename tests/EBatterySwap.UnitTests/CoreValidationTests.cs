using EBatterySwap.Application.Common.Results;
using EBatterySwap.Application.Features.Auth.DTOs;
using EBatterySwap.Application.Features.Auth.Validators;
using EBatterySwap.Application.Features.Users.Validators;
using EBatterySwap.Application.Features.Vehicles.DTOs;
using EBatterySwap.Application.Features.Vehicles.Validators;
using EBatterySwap.Domain.Enums;
using EBatterySwap.Infrastructure.Persistence.Converters;
using EBatterySwap.Infrastructure.Security;
using Xunit;

namespace EBatterySwap.UnitTests;

public sealed class CoreValidationTests
{
    [Theory]
    [InlineData("", false)]
    [InlineData("short", false)]
    [InlineData("1234567", false)]
    [InlineData("12345678", true)]
    [InlineData("valid-password-123", true)]
    public void Registration_password_boundaries(string password, bool valid) =>
        Assert.Equal(valid, new RegisterRequestValidator().Validate(new RegisterRequest("test@example.com", password, "Customer")).IsValid);

    [Fact]
    public void Registration_rejects_whitespace_name_and_oversized_password()
    {
        var validator = new RegisterRequestValidator();
        Assert.False(validator.Validate(new RegisterRequest("test@example.com", "valid-password-123", "  ")).IsValid);
        Assert.False(validator.Validate(new RegisterRequest("test@example.com", new string('x', 129), "Name")).IsValid);
    }

    [Theory]
    [InlineData(0, false)]
    [InlineData(1, true)]
    [InlineData(2, true)]
    [InlineData(3, false)]
    public void Vehicle_capacity_must_be_one_or_two(byte count, bool valid) =>
        Assert.Equal(valid, new CreateVehicleValidator().Validate(new CreateVehicleRequest("59-A123", "Model", count)).IsValid);

    [Theory]
    [InlineData(0, 20, false)]
    [InlineData(1, 0, false)]
    [InlineData(1, 101, false)]
    [InlineData(1, 100, true)]
    [InlineData(int.MaxValue, 100, false)]
    public void Paging_prevents_unbounded_or_overflowing_queries(int page, int size, bool valid) =>
        Assert.Equal(valid, new PageRequestValidator().Validate(new PageRequest(page, size)).IsValid);

    [Fact]
    public void Enum_converter_matches_sql_multiword_literals()
    {
        Assert.Equal("PARTIALLY_COMPLETED", EnumText<SwapSessionStatus>.ToText(SwapSessionStatus.PartiallyCompleted));
        Assert.Equal(AssignmentSource.InitialHandover, EnumText<AssignmentSource>.FromText("INITIAL_HANDOVER"));
        Assert.Equal("IN_TRANSIT", EnumText<BatteryLocationType>.ToText(BatteryLocationType.InTransit));
        Assert.Throws<InvalidOperationException>(() => EnumText<UserStatus>.FromText("NOT_A_STATUS"));
    }

    [Fact]
    public void Password_hash_is_salted_and_preserves_whitespace()
    {
        var service = new PasswordService();
        var first = service.Hash("  Secret-password!  ");
        Assert.NotEqual(first, service.Hash("  Secret-password!  "));
        Assert.True(service.Verify(first, "  Secret-password!  "));
        Assert.False(service.Verify(first, "Secret-password!"));
        Assert.False(service.Verify("REPLACE_WITH_VALID_PASSWORD_HASH", "Secret-password!"));
        Assert.False(service.Verify(null, "Secret-password!"));
    }
}
