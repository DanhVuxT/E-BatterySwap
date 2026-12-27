using EBatterySwap.Application.Common.Results;
using EBatterySwap.Application.Features.Swaps;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace EBatterySwap.API.Controllers;

[ApiController, Authorize(Roles = "STAFF,ADMIN"), Route("api/operations/swaps")]
public sealed class OperationsSwapsController(SwapService swaps) : ControllerBase
{
    [HttpPost("{id:long}/reconcile")]
    public async Task<ActionResult<ApiResponse<ReconcileDto>>> Reconcile(long id, CancellationToken ct) =>
        StatusCode(202, new ApiResponse<ReconcileDto>(await swaps.RequestReconciliationAsync(id, ct),
            HttpContext.TraceIdentifier));
}
