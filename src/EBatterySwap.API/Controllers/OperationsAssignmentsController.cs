using EBatterySwap.Application.Common.Results;
using EBatterySwap.Application.Features.Assignments;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace EBatterySwap.API.Controllers;

[ApiController, Authorize(Roles = "STAFF,ADMIN"), Route("api/operations/assignments")]
public sealed class OperationsAssignmentsController(AssignmentService assignments) : ControllerBase
{
    [HttpPost("{id:long}/return-to-storage")]
    public async Task<ActionResult<ApiResponse<AssignmentDto>>> ReturnToStorage(long id,
        ReturnToStorageRequest request, CancellationToken ct) =>
        Ok(new ApiResponse<AssignmentDto>(await assignments.ReturnToStorageAsync(id, request, ct),
            HttpContext.TraceIdentifier));
}
