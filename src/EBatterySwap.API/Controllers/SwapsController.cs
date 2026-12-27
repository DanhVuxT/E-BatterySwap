using EBatterySwap.Application.Common.Results;
using EBatterySwap.Application.Features.Swaps;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace EBatterySwap.API.Controllers;

[ApiController, Authorize, Route("api/swaps")]
public sealed class SwapsController(SwapService swaps) : ControllerBase
{
    [HttpGet("by-request"), Authorize(Roles = "CUSTOMER")]
    public async Task<ActionResult<ApiResponse<SwapDto>>> FindByRequest([FromQuery] string key, CancellationToken ct) =>
        Ok(new ApiResponse<SwapDto>(await swaps.FindByRequestAsync(key, ct), HttpContext.TraceIdentifier));
    [HttpGet("{id:long}/progress")]
    public async Task<IActionResult> Progress(long id,CancellationToken ct)=>Ok(new ApiResponse<SwapProgressDto>(await swaps.ProgressAsync(id,ct),HttpContext.TraceIdentifier));
    [HttpPost, Authorize(Roles = "CUSTOMER")]
    public async Task<ActionResult<ApiResponse<SwapDto>>> Create(CreateSwapRequest request, CancellationToken ct)
    {
        var result = await swaps.CreateAsync(request, Request.Headers["Idempotency-Key"].ToString(), ct);
        Response.Headers.Location = $"/api/swaps/{result.SwapSessionId}";
        return StatusCode(202, new ApiResponse<SwapDto>(result, HttpContext.TraceIdentifier));
    }
    [HttpGet]
    public async Task<ActionResult<ApiResponse<PagedResult<SwapDto>>>> List([FromQuery] PageRequest request, CancellationToken ct) =>
        Ok(new ApiResponse<PagedResult<SwapDto>>(await swaps.ListAsync(request, ct), HttpContext.TraceIdentifier));
    [HttpGet("{id:long}")]
    public async Task<ActionResult<ApiResponse<SwapDto>>> Get(long id, CancellationToken ct) =>
        Ok(new ApiResponse<SwapDto>(await swaps.GetAsync(id, ct), HttpContext.TraceIdentifier));
    [HttpPost("{id:long}/cancel"), Authorize(Roles = "CUSTOMER")]
    public async Task<ActionResult<ApiResponse<SwapDto>>> Cancel(long id, CancellationToken ct) =>
        Ok(new ApiResponse<SwapDto>(await swaps.CancelAsync(id, ct), HttpContext.TraceIdentifier));
}
