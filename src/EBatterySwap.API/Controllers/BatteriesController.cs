using EBatterySwap.Application.Common.Results;
using EBatterySwap.Application.Features.Inventory;
using EBatterySwap.Application.Features.Assignments;
using EBatterySwap.Application.Features.Telemetry;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace EBatterySwap.API.Controllers;

[ApiController, Authorize(Roles = "STAFF,ADMIN"), Route("api/batteries")]
public sealed class BatteriesController(BatteryService batteries, AssignmentService assignments, TelemetryService telemetry) : ControllerBase
{
    [HttpGet]
    public async Task<ActionResult<ApiResponse<PagedResult<BatteryDto>>>> List([FromQuery] PageRequest request, CancellationToken ct) =>
        Ok(new ApiResponse<PagedResult<BatteryDto>>(await batteries.ListAsync(request, ct), HttpContext.TraceIdentifier));
    [HttpGet("{id:long}")]
    public async Task<ActionResult<ApiResponse<BatteryDto>>> Get(long id, CancellationToken ct) =>
        Ok(new ApiResponse<BatteryDto>(await batteries.GetAsync(id, ct), HttpContext.TraceIdentifier));
    [HttpGet("{id:long}/assignments")]
    public async Task<ActionResult<ApiResponse<PagedResult<AssignmentDto>>>> Assignments(long id, [FromQuery] PageRequest request, CancellationToken ct) =>
        Ok(new ApiResponse<PagedResult<AssignmentDto>>(await assignments.ListBatteryAssignmentsAsync(id, request, ct), HttpContext.TraceIdentifier));
    [HttpGet("{id:long}/telemetry")]
    public async Task<ActionResult<ApiResponse<PagedResult<TelemetryDto>>>> Telemetry(long id, [FromQuery] PageRequest request, CancellationToken ct) =>
        Ok(new ApiResponse<PagedResult<TelemetryDto>>(await telemetry.ListAsync(id, request, ct), HttpContext.TraceIdentifier));
    [HttpGet("{id:long}/telemetry/latest")]
    public async Task<ActionResult<ApiResponse<TelemetryDto>>> LatestTelemetry(long id, CancellationToken ct) =>
        Ok(new ApiResponse<TelemetryDto>(await telemetry.LatestAsync(id, ct), HttpContext.TraceIdentifier));
    [HttpPost, Authorize(Roles = "ADMIN")]
    public async Task<ActionResult<ApiResponse<BatteryDto>>> Create(CreateBatteryRequest request, CancellationToken ct)
    {
        var result = await batteries.CreateAsync(request, ct);
        return CreatedAtAction(nameof(Get), new { id = result.BatteryId }, new ApiResponse<BatteryDto>(result, HttpContext.TraceIdentifier));
    }
    [HttpPatch("{id:long}/operational-status")]
    public async Task<ActionResult<ApiResponse<BatteryDto>>> UpdateStatus(long id, UpdateBatteryStatusRequest request, CancellationToken ct) =>
        Ok(new ApiResponse<BatteryDto>(await batteries.UpdateStatusAsync(id, request, ct), HttpContext.TraceIdentifier));
    [HttpPost("{id:long}/move-stored")]
    public async Task<ActionResult<ApiResponse<BatteryDto>>> MoveStored(long id, MoveStoredBatteryRequest request, CancellationToken ct) =>
        Ok(new ApiResponse<BatteryDto>(await batteries.MoveStoredAsync(id, request, ct), HttpContext.TraceIdentifier));
}
