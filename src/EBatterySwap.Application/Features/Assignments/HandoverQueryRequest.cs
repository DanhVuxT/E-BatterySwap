using EBatterySwap.Application.Common.Results;
namespace EBatterySwap.Application.Features.Assignments;
public sealed record HandoverQueryRequest(int Page = 1, int PageSize = 20, long? BatteryId = null,
    long? RecordedByUserId = null, long? CustomerId = null, DateTimeOffset? From = null, DateTimeOffset? To = null) : PageRequest(Page, PageSize);
