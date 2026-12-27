using EBatterySwap.Application.Common.Results;
using EBatterySwap.Application.Features.Vehicles;
using EBatterySwap.Application.Features.Vehicles.DTOs;
using EBatterySwap.Application.Features.Assignments;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
namespace EBatterySwap.API.Controllers;
[ApiController, Authorize(Roles = "CUSTOMER")]
[ProducesResponseType<ProblemDetails>(400)]
[ProducesResponseType<ProblemDetails>(401)]
[ProducesResponseType<ProblemDetails>(403)]
[ProducesResponseType<ProblemDetails>(404)]
[ProducesResponseType<ProblemDetails>(409)]
[ProducesResponseType<ProblemDetails>(500)]
[ProducesResponseType<ProblemDetails>(503)]
[Route("api/vehicles")]
public sealed class VehiclesController(VehicleService vehicles, AssignmentService assignments) : ControllerBase
{
    [HttpGet]
    public async Task<ActionResult<ApiResponse<PagedResult<VehicleDto>>>> List([FromQuery] PageRequest request, CancellationToken ct) =>
        Ok(new ApiResponse<PagedResult<VehicleDto>>(await vehicles.ListAsync(request, ct), HttpContext.TraceIdentifier));
    [HttpGet("{id:long}")]
    public async Task<ActionResult<ApiResponse<VehicleDto>>> Get(long id, CancellationToken ct) =>
        Ok(new ApiResponse<VehicleDto>(await vehicles.GetAsync(id, ct), HttpContext.TraceIdentifier));
    [HttpGet("{id:long}/assignments")]
    public async Task<ActionResult<ApiResponse<PagedResult<AssignmentDto>>>> Assignments(long id, [FromQuery] PageRequest request, CancellationToken ct) =>
        Ok(new ApiResponse<PagedResult<AssignmentDto>>(await assignments.ListVehicleAssignmentsAsync(id, request, ct), HttpContext.TraceIdentifier));
    [HttpPost]
    [ProducesResponseType<ApiResponse<VehicleDto>>(201)]
    public async Task<ActionResult<ApiResponse<VehicleDto>>> Create(CreateVehicleRequest request, CancellationToken ct)
    {
        var result = await vehicles.CreateAsync(request, ct);
        return CreatedAtAction(nameof(Get), new { id = result.VehicleId }, new ApiResponse<VehicleDto>(result, HttpContext.TraceIdentifier));
    }
    [HttpPut("{id:long}")]
    public async Task<ActionResult<ApiResponse<VehicleDto>>> Update(long id, UpdateVehicleRequest request, CancellationToken ct) =>
        Ok(new ApiResponse<VehicleDto>(await vehicles.UpdateAsync(id, request, ct), HttpContext.TraceIdentifier));
}
