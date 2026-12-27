using EBatterySwap.Application.Common.Results;
using EBatterySwap.Application.Features.Telemetry;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace EBatterySwap.API.Controllers;

[ApiController, Authorize(Roles = "STAFF,ADMIN"), Route("api/operations/batteries")]
public sealed class OperationsTelemetryController(TelemetryService telemetry) : ControllerBase
{
    [HttpPost("{id:long}/telemetry")]
    public async Task<ActionResult<ApiResponse<TelemetryDto>>> Record(long id,
        RecordManualTelemetryRequest request, CancellationToken ct)
    {
        var result = await telemetry.RecordManualAsync(id, request, Request.Headers["Idempotency-Key"].ToString(), ct);
        return StatusCode(201, new ApiResponse<TelemetryDto>(result, HttpContext.TraceIdentifier));
    }
}
