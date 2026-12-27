using EBatterySwap.Application.Common.Results;
using EBatterySwap.Application.Features.Monitoring;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace EBatterySwap.API.Controllers;

[ApiController, Authorize(Roles = "STAFF,ADMIN"), Route("api/alerts")]
public sealed class AlertsController(MonitoringService monitoring) : ControllerBase
{
    [HttpGet]
    public async Task<ActionResult<ApiResponse<PagedResult<AlertDto>>>> List([FromQuery] PageRequest request,
        [FromQuery] long? stationId, CancellationToken ct) =>
        Ok(new ApiResponse<PagedResult<AlertDto>>(await monitoring.AlertsAsync(stationId, request, ct), HttpContext.TraceIdentifier));
    [HttpGet("{id:long}")]
    public async Task<ActionResult<ApiResponse<AlertDto>>> Get(long id, CancellationToken ct) =>
        Ok(new ApiResponse<AlertDto>(await monitoring.AlertAsync(id, ct), HttpContext.TraceIdentifier));
    [HttpPost("{id:long}/acknowledge")]
    public async Task<ActionResult<ApiResponse<AlertDto>>> Acknowledge(long id, AlertActionRequest request, CancellationToken ct) =>
        Ok(new ApiResponse<AlertDto>(await monitoring.AcknowledgeAsync(id, request, ct), HttpContext.TraceIdentifier));
    [HttpPost("{id:long}/resolve")]
    public async Task<ActionResult<ApiResponse<AlertDto>>> Resolve(long id, AlertActionRequest request, CancellationToken ct) =>
        Ok(new ApiResponse<AlertDto>(await monitoring.ResolveAsync(id, request, ct), HttpContext.TraceIdentifier));
}
