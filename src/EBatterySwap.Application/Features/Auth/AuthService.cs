using EBatterySwap.Application.Common.Exceptions;
using EBatterySwap.Application.Common.Validation;
using EBatterySwap.Application.Features.Auth.DTOs;
using EBatterySwap.Application.Features.Users.DTOs;
using EBatterySwap.Application.Interfaces;
using EBatterySwap.Domain.Entities;
using EBatterySwap.Domain.Enums;
using FluentValidation;
namespace EBatterySwap.Application.Features.Auth;
public sealed class AuthService(IUserRepository users, IRoleRepository roles, IUnitOfWork unitOfWork,
    IPasswordService passwords, ITokenService tokens, IValidator<RegisterRequest> registerValidator, IValidator<LoginRequest> loginValidator,
    IAccountRecovery recovery)
{
    public async Task ChangePasswordAsync(long userId, ChangePasswordRequest request, CancellationToken ct)
    {
        if (string.IsNullOrEmpty(request.CurrentPassword) || request.NewPassword is null || request.NewPassword.Length is < 8 or > 128)
            throw new EBatterySwap.Application.Common.Exceptions.ValidationException(new Dictionary<string, string[]> { ["newPassword"] = ["Mật khẩu phải có từ 8 đến 128 ký tự."] });
        await unitOfWork.ExecuteSerializableAsync(async token =>
        {
            var user = await users.FindByIdAsync(userId, token) ?? throw new UnauthorizedException();
            if (!passwords.Verify(user.PasswordHash, request.CurrentPassword)) throw new UnauthorizedException();
            if (passwords.Verify(user.PasswordHash, request.NewPassword))
                throw new EBatterySwap.Application.Common.Exceptions.ValidationException(new Dictionary<string, string[]> { ["newPassword"] = ["Mật khẩu mới phải khác mật khẩu hiện tại."] });
            user.PasswordHash = passwords.Hash(request.NewPassword);
            user.UpdatedAt = DateTime.UtcNow;
            await unitOfWork.SaveChangesAsync(token);
            return true;
        }, ct);
    }
    public async Task<UserDto> RegisterAsync(RegisterRequest request, CancellationToken ct)
    {
        await ValidationGuard.CheckAsync(registerValidator, request, ct);
        return await unitOfWork.ExecuteSerializableAsync(async token =>
        {
        var email = request.Email.Trim().ToUpperInvariant();
        if (await users.FindByEmailAsync(email, token) is not null) throw new ConflictException("Email is already registered.");
        var role = await roles.FindByCodeAsync("CUSTOMER", token);
        if (role is null || !role.IsActive) throw new InvalidOperationException("Active CUSTOMER role is required.");
        var user = new User { Email = email, FullName = request.FullName.Trim(), PasswordHash = passwords.Hash(request.Password),
            Role = role, RoleId = role.RoleId, Status = UserStatus.Active, CreatedAt = DateTime.UtcNow };
        users.Add(user);
        await unitOfWork.SaveChangesAsync(token);
        await recovery.QueueVerificationForNewUserAsync(user.UserId, token);
        return UserDto.From(user);
        }, ct);
    }
    public async Task<LoginResponse> LoginAsync(LoginRequest request, CancellationToken ct)
    {
        await ValidationGuard.CheckAsync(loginValidator, request, ct);
        var user = await users.FindByEmailAsync(request.Email.Trim().ToUpperInvariant(), ct);
        var validPassword = passwords.Verify(user?.PasswordHash, request.Password);
        if (!validPassword || user is null || user.Status != UserStatus.Active || !user.Role.IsActive) throw new UnauthorizedException();
        var token = tokens.Issue(user);
        return new(token.AccessTokenValue, token.ExpiresAt);
    }
}
