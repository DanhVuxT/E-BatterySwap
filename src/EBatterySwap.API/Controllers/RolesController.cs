using EBatterySwap.Application.Common.Results;
using EBatterySwap.Application.Features.Users;
using EBatterySwap.Application.Features.Users.DTOs;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace EBatterySwap.API.Controllers;

[ApiController, Authorize(Roles = "ADMIN"), Route("api/roles")]
public sealed class RolesController(UserService users) : ControllerBase
{
    [HttpGet]
    public async Task<ActionResult<ApiResponse<IReadOnlyList<RoleDto>>>> List(CancellationToken ct)
    {
        return Ok(new ApiResponse<IReadOnlyList<RoleDto>>(await users.ListRolesAsync(ct), HttpContext.TraceIdentifier));
    }
}
