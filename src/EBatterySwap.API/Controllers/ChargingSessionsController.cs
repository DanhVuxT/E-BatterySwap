using EBatterySwap.Application.Common.Results;
using EBatterySwap.Application.Features.Charging;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using EBatterySwap.Application.Features.Telemetry;

namespace EBatterySwap.API.Controllers;

[ApiController, Authorize(Roles = "STAFF,ADMIN"), Route("api/charging-sessions")]
public sealed class ChargingSessionsController(ChargingService charging) : ControllerBase
{
    [HttpGet("{id:long}/telemetry")]
    public async Task<ActionResult<ApiResponse<PagedResult<TelemetryDto>>>> Telemetry(long id,
        [FromQuery] PageRequest request, CancellationToken ct) =>
        Ok(new ApiResponse<PagedResult<TelemetryDto>>(await charging.TelemetryAsync(id, request, ct), HttpContext.TraceIdentifier));
    [HttpGet]
    public async Task<ActionResult<ApiResponse<PagedResult<ChargingSessionDto>>>> List([FromQuery] PageRequest request, CancellationToken ct) =>
        Ok(new ApiResponse<PagedResult<ChargingSessionDto>>(await charging.ListAsync(request, ct), HttpContext.TraceIdentifier));
    [HttpGet("{id:long}")]
    public async Task<ActionResult<ApiResponse<ChargingSessionDto>>> Get(long id, CancellationToken ct) =>
        Ok(new ApiResponse<ChargingSessionDto>(await charging.GetAsync(id, ct), HttpContext.TraceIdentifier));
    [HttpPost("{id:long}/stop")]
    public async Task<ActionResult<ApiResponse<ChargingCommandDto>>> Stop(long id, StopChargingRequest request, CancellationToken ct) =>
        StatusCode(202, new ApiResponse<ChargingCommandDto>(await charging.StopAsync(id, request, ct), HttpContext.TraceIdentifier));
}
