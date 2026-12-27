using EBatterySwap.Application.Common.Results;
using EBatterySwap.Application.Features.Auth;
using EBatterySwap.Application.Features.Auth.DTOs;
using EBatterySwap.Application.Features.Users;
using EBatterySwap.Application.Features.Users.DTOs;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
namespace EBatterySwap.API.Controllers;
[ApiController]
[ProducesResponseType<ProblemDetails>(400)]
[ProducesResponseType<ProblemDetails>(401)]
[ProducesResponseType<ProblemDetails>(409)]
[ProducesResponseType<ProblemDetails>(429)]
[ProducesResponseType<ProblemDetails>(500)]
[ProducesResponseType<ProblemDetails>(503)]
[Route("api/auth")]
public sealed class AuthController(AuthService auth, UserService users) : ControllerBase
{
    [HttpPost("change-password"), Microsoft.AspNetCore.Authorization.Authorize]
    public async Task<IActionResult> ChangePassword(ChangePasswordRequest request, CancellationToken ct)
    {
        var id = long.Parse(User.FindFirst("sub")!.Value, System.Globalization.CultureInfo.InvariantCulture);
        await auth.ChangePasswordAsync(id, request, ct);
        return Ok(new ApiResponse<object>(new { message = "Đã đổi mật khẩu. Vui lòng đăng nhập lại." }, HttpContext.TraceIdentifier));
    }
    [HttpPost("register"), AllowAnonymous, EnableRateLimiting("auth")]
    [ProducesResponseType<ApiResponse<UserDto>>(201)]
    public async Task<ActionResult<ApiResponse<UserDto>>> Register(RegisterRequest request, CancellationToken ct)
    {
        var result = await auth.RegisterAsync(request, ct);
        return StatusCode(201, new ApiResponse<UserDto>(result, HttpContext.TraceIdentifier));
    }
    [HttpPost("login"), AllowAnonymous, EnableRateLimiting("auth")]
    [ProducesResponseType<ApiResponse<LoginResponse>>(200)]
    public async Task<ActionResult<ApiResponse<LoginResponse>>> Login(LoginRequest request, CancellationToken ct) =>
        Ok(new ApiResponse<LoginResponse>(await auth.LoginAsync(request, ct), HttpContext.TraceIdentifier));
    [HttpGet("me")]
    public async Task<ActionResult<ApiResponse<UserDto>>> Me(CancellationToken ct) =>
        Ok(new ApiResponse<UserDto>(await users.MeAsync(ct), HttpContext.TraceIdentifier));
}
