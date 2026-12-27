using EBatterySwap.Application.Common.Results;
using EBatterySwap.Application.Features.Inventory;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace EBatterySwap.API.Controllers;

[ApiController, Authorize, Route("api/stations")]
public sealed class StationsController(StationService stations) : ControllerBase
{
    [HttpGet("resolve-code")]
    public async Task<ActionResult<ApiResponse<StationDto>>> ResolveCode([FromQuery] string code, CancellationToken ct) =>
        Ok(new ApiResponse<StationDto>(await stations.ResolveCodeAsync(code, ct), HttpContext.TraceIdentifier));
    [HttpGet("{id:long}/qr"), Authorize(Roles = "ADMIN")]
    public async Task<IActionResult> Qr(long id,CancellationToken ct)=>Ok(new ApiResponse<object>(new {qrIdentifier=await stations.QrAsync(id,ct)},HttpContext.TraceIdentifier));
    [HttpGet]
    public async Task<ActionResult<ApiResponse<PagedResult<StationDto>>>> List([FromQuery] StationQueryRequest request, CancellationToken ct) =>
        Ok(new ApiResponse<PagedResult<StationDto>>(await stations.ListAsync(request, ct), HttpContext.TraceIdentifier));
    [HttpGet("resolve-qr")]
    public async Task<ActionResult<ApiResponse<StationDto>>> ResolveQr([FromQuery] string qr, CancellationToken ct) =>
        Ok(new ApiResponse<StationDto>(await stations.ResolveQrAsync(qr, ct), HttpContext.TraceIdentifier));
    [HttpGet("{id:long}")]
    public async Task<ActionResult<ApiResponse<StationDto>>> Get(long id, CancellationToken ct) =>
        Ok(new ApiResponse<StationDto>(await stations.GetAsync(id, ct), HttpContext.TraceIdentifier));
    [HttpPost, Authorize(Roles = "ADMIN")]
    public async Task<ActionResult<ApiResponse<StationDto>>> Create(CreateStationRequest request, CancellationToken ct)
    {
        var result = await stations.CreateAsync(request, ct);
        return CreatedAtAction(nameof(Get), new { id = result.StationId }, new ApiResponse<StationDto>(result, HttpContext.TraceIdentifier));
    }
    [HttpPut("{id:long}"), Authorize(Roles = "ADMIN")]
    public async Task<ActionResult<ApiResponse<StationDto>>> Update(long id, UpdateStationRequest request, CancellationToken ct) =>
        Ok(new ApiResponse<StationDto>(await stations.UpdateAsync(id, request, ct), HttpContext.TraceIdentifier));
    [HttpPatch("{id:long}/operational-status"), Authorize(Roles = "STAFF,ADMIN")]
    public async Task<ActionResult<ApiResponse<StationDto>>> UpdateStatus(long id, UpdateStationStatusRequest request, CancellationToken ct) =>
        Ok(new ApiResponse<StationDto>(await stations.UpdateStatusAsync(id, request, ct), HttpContext.TraceIdentifier));
    [HttpGet("{id:long}/slots"), Authorize(Roles = "STAFF,ADMIN")]
    public async Task<ActionResult<ApiResponse<PagedResult<SlotDto>>>> ListSlots(long id, [FromQuery] PageRequest request, CancellationToken ct) =>
        Ok(new ApiResponse<PagedResult<SlotDto>>(await stations.ListSlotsAsync(id, request, ct), HttpContext.TraceIdentifier));
    [HttpPost("{id:long}/slots"), Authorize(Roles = "ADMIN")]
    public async Task<ActionResult<ApiResponse<SlotDto>>> CreateSlot(long id, CreateSlotRequest request, CancellationToken ct)
    {
        var result = await stations.CreateSlotAsync(id, request, ct);
        return Created($"/api/slots/{result.SlotId}", new ApiResponse<SlotDto>(result, HttpContext.TraceIdentifier));
    }
}
