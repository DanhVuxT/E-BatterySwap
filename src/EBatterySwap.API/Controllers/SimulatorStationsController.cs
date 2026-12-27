using EBatterySwap.Application.Common.Results;
using EBatterySwap.Application.Features.Simulator;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace EBatterySwap.API.Controllers;

[ApiController, AllowAnonymous, Route("api/simulator/stations/{stationId:long}")]
public sealed class SimulatorStationsController(StationGatewayService gateway, StationEventInboxService inbox) : ControllerBase
{
    [HttpPost("snapshots"), RequestSizeLimit(262144)]
    public async Task<ActionResult<ApiResponse<IReadOnlyList<StationEventReceipt>>>> Snapshot(
        long stationId, StationSnapshotRequest request, CancellationToken ct)
    {
        if (request.Slots is null || request.Slots.Count is < 1 or > 100)
            throw new EBatterySwap.Application.Common.Exceptions.ValidationException(
                new Dictionary<string, string[]> { ["slots"] = ["Snapshot must contain 1–100 slots."] });
        var payload = JsonSerializer.SerializeToElement(new { version = request.Version, slots = request.Slots });
        var receipts = await inbox.IngestAsync(stationId,
            Request.Headers["X-Station-Key-Id"].ToString(), Request.Headers["X-Station-Secret"].ToString(),
            [new StationEventInput(request.Version, request.EventIdentifier, "SNAPSHOT",
                request.OccurredAt, request.CommandId, null, null, payload)], ct);
        return StatusCode(receipts.Any(x => x.Status >= 400) ? 207 : 202,
            new ApiResponse<IReadOnlyList<StationEventReceipt>>(receipts, HttpContext.TraceIdentifier));
    }
    [HttpPost("events"), RequestSizeLimit(262144)]
    public async Task<ActionResult<ApiResponse<IReadOnlyList<StationEventReceipt>>>> IngestEvents(
        long stationId, [FromBody] JsonElement body, CancellationToken ct)
    {
        var options = new JsonSerializerOptions(JsonSerializerDefaults.Web)
        { UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow };
        IReadOnlyList<StationEventInput> inputs = body.ValueKind switch
        {
            JsonValueKind.Object => [body.Deserialize<StationEventInput>(options)!],
            JsonValueKind.Array => body.Deserialize<List<StationEventInput>>(options) ?? [],
            _ => throw new EBatterySwap.Application.Common.Exceptions.ValidationException(
                new Dictionary<string, string[]> { ["events"] = ["Expected an event or an array of events."] })
        };
        var receipts = await inbox.IngestAsync(stationId,
            Request.Headers["X-Station-Key-Id"].ToString(), Request.Headers["X-Station-Secret"].ToString(),
            inputs, ct);
        var status = receipts.Any(x => x.Status >= 400) ? 207 : 202;
        return StatusCode(status, new ApiResponse<IReadOnlyList<StationEventReceipt>>(receipts, HttpContext.TraceIdentifier));
    }
    [HttpGet("commands")]
    public async Task<ActionResult<ApiResponse<IReadOnlyList<SimulatorCommandDto>>>> PollCommands(long stationId,
        [FromQuery] int limit = 10, CancellationToken ct = default) =>
        Ok(new ApiResponse<IReadOnlyList<SimulatorCommandDto>>(await gateway.PollCommandsAsync(stationId,
            Request.Headers["X-Station-Key-Id"].ToString(), Request.Headers["X-Station-Secret"].ToString(),
            limit, ct), HttpContext.TraceIdentifier));
    [HttpPost("heartbeat")]
    public async Task<ActionResult<ApiResponse<HeartbeatDto>>> Heartbeat(long stationId,
        HeartbeatRequest request, CancellationToken ct) =>
        Ok(new ApiResponse<HeartbeatDto>(await gateway.HeartbeatAsync(stationId,
            Request.Headers["X-Station-Key-Id"].ToString(), Request.Headers["X-Station-Secret"].ToString(),
            request, ct), HttpContext.TraceIdentifier));
}
