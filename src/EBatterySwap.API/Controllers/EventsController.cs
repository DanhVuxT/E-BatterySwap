using EBatterySwap.Application.Common.Results;
using EBatterySwap.Application.Features.Monitoring;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace EBatterySwap.API.Controllers;

[ApiController, Authorize(Roles = "STAFF,ADMIN"), Route("api/events")]
public sealed class EventsController(MonitoringService monitoring) : ControllerBase
{
    [HttpGet]
    public async Task<ActionResult<ApiResponse<PagedResult<EventDto>>>> List([FromQuery] PageRequest request,
        [FromQuery] long? stationId, CancellationToken ct) =>
        Ok(new ApiResponse<PagedResult<EventDto>>(await monitoring.EventsAsync(stationId, request, ct), HttpContext.TraceIdentifier));
    [HttpGet("{id:long}")]
    public async Task<ActionResult<ApiResponse<EventDto>>> Get(long id, CancellationToken ct) =>
        Ok(new ApiResponse<EventDto>(await monitoring.EventAsync(id, ct), HttpContext.TraceIdentifier));
}
