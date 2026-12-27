namespace EBatterySwap.Application.Common.Results;
public sealed record ApiResponse<T>(T Data, string TraceId);
