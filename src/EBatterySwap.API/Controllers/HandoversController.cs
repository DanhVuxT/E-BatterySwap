using EBatterySwap.Application.Common.Results;
using EBatterySwap.Application.Features.Assignments;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace EBatterySwap.API.Controllers;

[ApiController, Authorize(Roles = "STAFF,ADMIN"), Route("api/handovers")]
public sealed class HandoversController(AssignmentService assignments) : ControllerBase
{
    [HttpPost]
    public async Task<ActionResult<ApiResponse<HandoverDto>>> Create(CreateHandoverRequest request, CancellationToken ct)
    {
        var result = await assignments.HandoverAsync(request, Request.Headers["Idempotency-Key"].ToString(), ct);
        return StatusCode(201, new ApiResponse<HandoverDto>(result, HttpContext.TraceIdentifier));
    }
    [HttpGet]
    public async Task<ActionResult<ApiResponse<PagedResult<AssignmentDto>>>> List([FromQuery] HandoverQueryRequest request,
        [FromQuery] long? vehicleId, CancellationToken ct) =>
        Ok(new ApiResponse<PagedResult<AssignmentDto>>(await assignments.ListHandoversAsync(vehicleId, request, ct), HttpContext.TraceIdentifier));
}
