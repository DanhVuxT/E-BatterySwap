using EBatterySwap.Application.Common.Exceptions;
using EBatterySwap.Application.Common.Results;
using EBatterySwap.Application.Common.Validation;
using EBatterySwap.Application.Features.Users.DTOs;
using EBatterySwap.Application.Interfaces;
using FluentValidation;
using EBatterySwap.Domain.Entities;
using EBatterySwap.Domain.Enums;
namespace EBatterySwap.Application.Features.Users;
public sealed class UserService(IUserRepository users, ICurrentUser currentUser, IUnitOfWork unitOfWork,
    IRoleRepository roles, IPasswordService passwords, IOperationAuditRepository audits, TimeProvider clock,
    IValidator<CreateStaffRequest> staffValidator,
    IValidator<UpdateProfileRequest> profileValidator, IValidator<UpdateUserStatusRequest> statusValidator, IValidator<PageRequest> pageValidator)
{
    public async Task<PagedResult<CustomerContactDto>> CustomersAsync(PageRequest request, CancellationToken ct)
    {
        var actor = await users.FindByIdAsync(currentUser.UserId, ct);
        if (actor is null || actor.Status != UserStatus.Active || !actor.Role.IsActive || actor.Role.RoleCode is not ("STAFF" or "ADMIN")) throw new ForbiddenException();
        await ValidationGuard.CheckAsync(pageValidator, request, ct);
        var (items, total) = await users.ListCustomersAsync(request.Page, request.PageSize, request.Search, ct);
        return new(items, total, request.Page, request.PageSize);
    }
    public async Task<IReadOnlyList<RoleDto>> ListRolesAsync(CancellationToken ct)
    {
        await RequireAdmin(ct);
        return (await roles.ListAsync(ct)).Select(x => new RoleDto(x.RoleId, x.RoleCode, x.RoleName, x.Description, x.IsActive)).ToArray();
    }
    public async Task<UserDto> MeAsync(CancellationToken ct) => UserDto.From(await users.FindByIdAsync(currentUser.UserId, ct) ?? throw new UnauthorizedException());
    public async Task<UserDto> UpdateProfileAsync(UpdateProfileRequest request, CancellationToken ct)
    {
        await ValidationGuard.CheckAsync(profileValidator, request, ct);
        var user = await users.FindByIdAsync(currentUser.UserId, ct) ?? throw new UnauthorizedException();
        user.FullName = request.FullName.Trim();
        user.PhoneNumber = string.IsNullOrWhiteSpace(request.PhoneNumber) ? null : request.PhoneNumber.Trim();
        user.UpdatedAt = DateTime.UtcNow;
        await unitOfWork.SaveChangesAsync(ct);
        return UserDto.From(user);
    }
    private async Task RequireAdmin(CancellationToken ct)
    {
        var actor = await users.FindByIdAsync(currentUser.UserId, ct);
        if (actor is null || actor.Status != Domain.Enums.UserStatus.Active || !actor.Role.IsActive || actor.Role.RoleCode != "ADMIN") throw new ForbiddenException();
    }
    public async Task<PagedResult<UserDto>> ListAsync(PageRequest request, CancellationToken ct)
        => await ListAsync(request, null, null, ct);
    public async Task<PagedResult<UserDto>> ListAsync(PageRequest request, string? role, string? status, CancellationToken ct)
    {
        await RequireAdmin(ct);
        await ValidationGuard.CheckAsync(pageValidator, request, ct);
        role = string.IsNullOrWhiteSpace(role) ? null : role.Trim().ToUpperInvariant();
        status = string.IsNullOrWhiteSpace(status) ? null : status.Trim().ToUpperInvariant();
        if (role is not null && role is not ("ADMIN" or "STAFF" or "CUSTOMER"))
            throw new EBatterySwap.Application.Common.Exceptions.ValidationException(new Dictionary<string, string[]> { ["role"] = ["Invalid role filter."] });
        if (status is not null && (!Enum.TryParse<UserStatus>(status, true, out var parsedStatus) || !Enum.IsDefined(parsedStatus)))
            throw new EBatterySwap.Application.Common.Exceptions.ValidationException(new Dictionary<string, string[]> { ["status"] = ["Invalid status filter."] });
        var (items, total) = await users.ListAsync(request.Page, request.PageSize, role, status, ct);
        return new(items.Select(UserDto.From).ToArray(), total, request.Page, request.PageSize);
    }
    public async Task<UserDto> GetAsync(long id, CancellationToken ct)
    {
        await RequireAdmin(ct);
        return UserDto.From(await users.FindByIdAsync(id, ct) ?? throw new NotFoundException("User", id));
    }
    public async Task<UserDto> CreateStaffAsync(CreateStaffRequest request, CancellationToken ct)
    {
        await RequireAdmin(ct);
        await ValidationGuard.CheckAsync(staffValidator, request, ct);
        var email = request.Email.Trim().ToUpperInvariant();
        if (await users.FindByEmailAsync(email, ct) is not null) throw new ConflictException("Email is already registered.");
        var role = await roles.FindByCodeAsync("STAFF", ct);
        if (role is null || !role.IsActive) throw new ConflictException("Active STAFF role is required.");
        return await unitOfWork.ExecuteSerializableAsync(async transactionCt =>
        {
        var user = new User { Email = email, FullName = request.FullName.Trim(), PhoneNumber = request.PhoneNumber?.Trim(),
            PasswordHash = passwords.Hash(request.Password), Role = await roles.FindByCodeAsync("STAFF", transactionCt) ?? throw new ConflictException("STAFF role is unavailable."), RoleId = role.RoleId,
            Status = UserStatus.Active, CreatedAt = DateTime.UtcNow };
            users.Add(user);
            await unitOfWork.SaveChangesAsync(transactionCt);
            audits.AddUserAction(currentUser.UserId, "CREATE_STAFF", "User", user.UserId);
            await unitOfWork.SaveChangesAsync(transactionCt);
            return UserDto.From(user);
        }, ct);
    }
    public async Task<UserDto> UpdateStatusAsync(long id, UpdateUserStatusRequest request, CancellationToken ct)
    {
        await RequireAdmin(ct);
        await ValidationGuard.CheckAsync(statusValidator, request, ct);
        var user = await users.FindByIdAsync(id, ct) ?? throw new NotFoundException("User", id);
        if (user.Role.RoleCode is not ("CUSTOMER" or "STAFF")) throw new ForbiddenException();
        user.Status = request.Status;
        user.UpdatedAt = clock.GetUtcNow().UtcDateTime;
        audits.AddUserAction(currentUser.UserId, "UPDATE_USER_STATUS", "User", user.UserId, request.Status.ToString());
        await unitOfWork.SaveChangesAsync(ct);
        return UserDto.From(user);
    }
}
