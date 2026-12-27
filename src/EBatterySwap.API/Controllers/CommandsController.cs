using EBatterySwap.Application.Common.Results;
using EBatterySwap.Application.Features.Monitoring;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace EBatterySwap.API.Controllers;

[ApiController, Authorize(Roles = "STAFF,ADMIN"), Route("api/commands")]
public sealed class CommandsController(MonitoringService monitoring) : ControllerBase
{
    [HttpGet]
    public async Task<ActionResult<ApiResponse<PagedResult<CommandDto>>>> List([FromQuery] PageRequest request,
        [FromQuery] long? stationId, CancellationToken ct) =>
        Ok(new ApiResponse<PagedResult<CommandDto>>(await monitoring.CommandsAsync(stationId, request, ct), HttpContext.TraceIdentifier));
    [HttpGet("{id:long}")]
    public async Task<ActionResult<ApiResponse<CommandDto>>> Get(long id, CancellationToken ct) =>
        Ok(new ApiResponse<CommandDto>(await monitoring.CommandAsync(id, ct), HttpContext.TraceIdentifier));
    [HttpPost("{id:long}/retry")]
    public async Task<ActionResult<ApiResponse<CommandDto>>> Retry(long id, CancellationToken ct) =>
        Ok(new ApiResponse<CommandDto>(await monitoring.RetrySnapshotAsync(id, ct), HttpContext.TraceIdentifier));
}
