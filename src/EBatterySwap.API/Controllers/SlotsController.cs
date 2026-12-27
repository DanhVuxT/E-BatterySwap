using EBatterySwap.Application.Common.Results;
using EBatterySwap.Application.Features.Inventory;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace EBatterySwap.API.Controllers;

[ApiController, Authorize(Roles = "STAFF,ADMIN"), Route("api/slots")]
public sealed class SlotsController(StationService stations) : ControllerBase
{
    [HttpPatch("{id:long}/operational-status")]
    public async Task<ActionResult<ApiResponse<SlotDto>>> UpdateStatus(long id, UpdateSlotStatusRequest request, CancellationToken ct) =>
        Ok(new ApiResponse<SlotDto>(await stations.UpdateSlotStatusAsync(id, request, ct), HttpContext.TraceIdentifier));
}
