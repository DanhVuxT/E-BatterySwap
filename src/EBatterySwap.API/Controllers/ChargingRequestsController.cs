using EBatterySwap.Application.Common.Results;
using EBatterySwap.Application.Features.Charging;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace EBatterySwap.API.Controllers;

[ApiController, Authorize(Roles = "STAFF,ADMIN"), Route("api/charging-requests")]
public sealed class ChargingRequestsController(ChargingService charging) : ControllerBase
{
    [HttpPost("{commandId:long}/reconcile")]
    public async Task<ActionResult<ApiResponse<ChargingCommandDto>>> Reconcile(long commandId, CancellationToken ct) =>
        StatusCode(202, new ApiResponse<ChargingCommandDto>(await charging.ReconcileAsync(commandId, ct), HttpContext.TraceIdentifier));
    [HttpPost]
    public async Task<ActionResult<ApiResponse<ChargingCommandDto>>> Start(CreateChargingRequest request, CancellationToken ct)
    {
        var result = await charging.StartAsync(request, Request.Headers["Idempotency-Key"].ToString(), ct);
        Response.Headers.Location = $"/api/commands/{result.CommandId}";
        return StatusCode(202, new ApiResponse<ChargingCommandDto>(result, HttpContext.TraceIdentifier));
    }
}
