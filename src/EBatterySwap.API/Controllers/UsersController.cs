using EBatterySwap.Application.Common.Results;
using EBatterySwap.Application.Features.Users;
using EBatterySwap.Application.Features.Users.DTOs;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
namespace EBatterySwap.API.Controllers;
[ApiController]
[ProducesResponseType<ProblemDetails>(400)]
[ProducesResponseType<ProblemDetails>(401)]
[ProducesResponseType<ProblemDetails>(403)]
[ProducesResponseType<ProblemDetails>(404)]
[ProducesResponseType<ProblemDetails>(500)]
[ProducesResponseType<ProblemDetails>(503)]
[Route("api/users")]
public sealed class UsersController(UserService users) : ControllerBase
{
    [HttpGet("me")]
    public async Task<ActionResult<ApiResponse<UserDto>>> Me(CancellationToken ct) =>
        Ok(new ApiResponse<UserDto>(await users.MeAsync(ct), HttpContext.TraceIdentifier));
    [HttpPut("me")]
    public async Task<ActionResult<ApiResponse<UserDto>>> UpdateProfile(UpdateProfileRequest request, CancellationToken ct) =>
        Ok(new ApiResponse<UserDto>(await users.UpdateProfileAsync(request, ct), HttpContext.TraceIdentifier));
    [HttpGet, Authorize(Roles = "ADMIN")]
    public async Task<ActionResult<ApiResponse<PagedResult<UserDto>>>> List([FromQuery] PageRequest request, [FromQuery] string? role, [FromQuery] string? status, CancellationToken ct) =>
        Ok(new ApiResponse<PagedResult<UserDto>>(await users.ListAsync(request, role, status, ct), HttpContext.TraceIdentifier));
    [HttpGet("{id:long}"), Authorize(Roles = "ADMIN")]
    public async Task<ActionResult<ApiResponse<UserDto>>> Get(long id, CancellationToken ct) =>
        Ok(new ApiResponse<UserDto>(await users.GetAsync(id, ct), HttpContext.TraceIdentifier));
    [HttpPost("staff"), Authorize(Roles = "ADMIN")]
    public async Task<ActionResult<ApiResponse<UserDto>>> CreateStaff(CreateStaffRequest request, CancellationToken ct)
    {
        var result = await users.CreateStaffAsync(request, ct);
        return CreatedAtAction(nameof(Get), new { id = result.UserId }, new ApiResponse<UserDto>(result, HttpContext.TraceIdentifier));
    }
    [HttpPatch("{id:long}/status"), Authorize(Roles = "ADMIN")]
    public async Task<ActionResult<ApiResponse<UserDto>>> UpdateStatus(long id, UpdateUserStatusRequest request, CancellationToken ct) =>
        Ok(new ApiResponse<UserDto>(await users.UpdateStatusAsync(id, request, ct), HttpContext.TraceIdentifier));
}
