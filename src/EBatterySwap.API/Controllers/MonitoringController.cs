using EBatterySwap.Application.Common.Results;
using EBatterySwap.Application.Features.Monitoring;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace EBatterySwap.API.Controllers;

[ApiController, Authorize(Roles = "STAFF,ADMIN"), Route("api/operations/monitoring")]
public sealed class MonitoringController(MonitoringService monitoring) : ControllerBase
{
    [HttpGet("dashboard")]
    public async Task<ActionResult<ApiResponse<DashboardDto>>> Dashboard(CancellationToken ct) =>
        Ok(new ApiResponse<DashboardDto>(await monitoring.DashboardAsync(ct), HttpContext.TraceIdentifier));
}
