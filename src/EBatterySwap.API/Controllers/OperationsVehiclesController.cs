using EBatterySwap.Application.Common.Results;
using EBatterySwap.Application.Features.Vehicles;
using EBatterySwap.Application.Features.Vehicles.DTOs;
using EBatterySwap.Application.Features.Assignments;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace EBatterySwap.API.Controllers;

[ApiController, Authorize(Roles = "STAFF,ADMIN"), Route("api/operations/vehicles")]
public sealed class OperationsVehiclesController(VehicleService vehicles, AssignmentService assignments) : ControllerBase
{
    [HttpGet]
    public async Task<ActionResult<ApiResponse<PagedResult<VehicleDto>>>> List([FromQuery] PageRequest request, CancellationToken ct) =>
        Ok(new ApiResponse<PagedResult<VehicleDto>>(await vehicles.ListForOperationsAsync(request, ct), HttpContext.TraceIdentifier));

    [HttpGet("{id:long}")]
    public async Task<ActionResult<ApiResponse<VehicleDto>>> Get(long id, CancellationToken ct) =>
        Ok(new ApiResponse<VehicleDto>(await vehicles.GetForOperationsAsync(id, ct), HttpContext.TraceIdentifier));
    [HttpGet("{id:long}/assignments")]
    public async Task<ActionResult<ApiResponse<PagedResult<AssignmentDto>>>> Assignments(long id, [FromQuery] PageRequest request, CancellationToken ct) =>
        Ok(new ApiResponse<PagedResult<AssignmentDto>>(await assignments.ListVehicleAssignmentsAsync(id, request, ct), HttpContext.TraceIdentifier));

    [HttpPatch("{id:long}/status")]
    public async Task<ActionResult<ApiResponse<VehicleDto>>> UpdateStatus(long id, UpdateVehicleStatusRequest request, CancellationToken ct) =>
        Ok(new ApiResponse<VehicleDto>(await vehicles.UpdateStatusForOperationsAsync(id, request, ct), HttpContext.TraceIdentifier));
}
