namespace EBatterySwap.Application.Common.Results;
public sealed record PagedResult<T>(IReadOnlyList<T> Items, int TotalCount, int Page, int PageSize);
public record PageRequest(int Page = 1, int PageSize = 20, string? Search = null, string? Status = null);
