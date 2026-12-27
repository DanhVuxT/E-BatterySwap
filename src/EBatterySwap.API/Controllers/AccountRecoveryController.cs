using System.ComponentModel.DataAnnotations;
using EBatterySwap.Application.Common.Results;
using EBatterySwap.Application.Interfaces;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
namespace EBatterySwap.API.Controllers;
[ApiController,Route("api/auth"),EnableRateLimiting("auth")]
public sealed class AccountRecoveryController(IAccountRecovery recovery,IUserRepository users,ICurrentUser current):ControllerBase
{
    public sealed record EmailRequest([Required,EmailAddress,MaxLength(254)]string Email);
    public sealed record ResetRequest([Required,EmailAddress,MaxLength(254)]string Email,[Required,StringLength(8,MinimumLength=8)]string Code,[Required,StringLength(128,MinimumLength=8)]string NewPassword);
    public sealed record CodeRequest([Required,StringLength(8,MinimumLength=8)]string Code);
    private IActionResult AcceptedMessage()=>Ok(new ApiResponse<object>(new{message="Nếu tài khoản hợp lệ, mã sẽ được gửi qua email. Kiểm tra hộp thư và thử lại sau 60 giây nếu cần."},HttpContext.TraceIdentifier));
    private IActionResult ConfirmResult(bool valid)=>valid?Ok(new ApiResponse<object>(new{message="Đã xác nhận. Vui lòng đăng nhập lại nếu đã đặt lại mật khẩu."},HttpContext.TraceIdentifier)):BadRequest(new ProblemDetails{Status=400,Title="Mã không hợp lệ, đã hết hạn hoặc đã được sử dụng."});
    [HttpPost("forgot-password"),AllowAnonymous]
    public async Task<IActionResult> Forgot(EmailRequest request,CancellationToken ct){await recovery.SendAsync(request.Email,"RESET",ct);return AcceptedMessage();}
    [HttpPost("reset-password"),AllowAnonymous]
    public async Task<IActionResult> Reset(ResetRequest request,CancellationToken ct)=>ConfirmResult(await recovery.ConfirmAsync(request.Email,request.Code,"RESET",request.NewPassword,ct));
    [HttpPost("email-verification/send"),Authorize]
    public async Task<IActionResult> Send(CancellationToken ct){var user=await users.FindByIdAsync(current.UserId,ct);await recovery.SendAsync(user!.Email,"VERIFY",ct);return AcceptedMessage();}
    [HttpPost("email-verification/confirm"),Authorize]
    public async Task<IActionResult> Confirm(CodeRequest request,CancellationToken ct){var user=await users.FindByIdAsync(current.UserId,ct);return ConfirmResult(await recovery.ConfirmAsync(user!.Email,request.Code,"VERIFY",null,ct));}
    [HttpGet("email-verification"),Authorize]
    public async Task<IActionResult> Status(CancellationToken ct)=>Ok(new ApiResponse<object>(new{verified=await recovery.IsVerifiedAsync(current.UserId,ct)},HttpContext.TraceIdentifier));
    [HttpPost("logout"),Authorize]
    public async Task<IActionResult> Logout(CancellationToken ct){await recovery.RevokeAsync(User.FindFirst("jti")!.Value,DateTimeOffset.FromUnixTimeSeconds(long.Parse(User.FindFirst("exp")!.Value)).UtcDateTime,ct);return Ok(new ApiResponse<object>(new{message="Đã đăng xuất."},HttpContext.TraceIdentifier));}
}
