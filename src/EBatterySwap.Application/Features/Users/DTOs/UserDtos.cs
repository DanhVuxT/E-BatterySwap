using EBatterySwap.Domain.Entities;
using EBatterySwap.Domain.Enums;
namespace EBatterySwap.Application.Features.Users.DTOs;
public sealed record UserDto(long UserId, string Email, string FullName, string? PhoneNumber, string Role, UserStatus Status)
{
    public static UserDto From(User user) => new(user.UserId, user.Email, user.FullName, user.PhoneNumber, user.Role.RoleCode, user.Status);
}
public sealed record UpdateProfileRequest(string FullName, string? PhoneNumber = null);
public sealed record CustomerContactDto(long UserId, string FullName, string Email, string? PhoneNumber);
public sealed record UpdateUserStatusRequest(UserStatus Status);
public sealed record CreateStaffRequest(string Email, string Password, string FullName, string? PhoneNumber = null);
public sealed record RoleDto(long RoleId, string RoleCode, string RoleName, string? Description, bool IsActive);
