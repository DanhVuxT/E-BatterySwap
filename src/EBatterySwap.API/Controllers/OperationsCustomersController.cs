using EBatterySwap.Application.Common.Results;
using EBatterySwap.Application.Features.Users;
using EBatterySwap.Application.Features.Users.DTOs;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace EBatterySwap.API.Controllers;

[ApiController, Authorize(Roles = "STAFF,ADMIN"), Route("api/operations/customers")]
public sealed class OperationsCustomersController(UserService users) : ControllerBase
{
    [HttpGet]
    public async Task<ActionResult<ApiResponse<PagedResult<CustomerContactDto>>>> List([FromQuery] PageRequest request, CancellationToken ct) =>
        Ok(new ApiResponse<PagedResult<CustomerContactDto>>(await users.CustomersAsync(request, ct), HttpContext.TraceIdentifier));
}
