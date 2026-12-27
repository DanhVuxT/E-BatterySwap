using EBatterySwap.Application.Common.Policy;
using EBatterySwap.Application.Common.Results;
using EBatterySwap.Domain.Enums;

namespace EBatterySwap.Application.Features.Inventory;

public sealed record StationQueryRequest(int Page = 1, int PageSize = 20, string? Search = null, string? Status = null,
    string? ConnectionStatus = null, bool? HasReadyBatteries = null, double? Latitude = null,
    double? Longitude = null, double? RadiusKm = null) : PageRequest(Page, PageSize, Search, Status);

public sealed record StationListFilter(StationConnectionStatus? ConnectionStatus, bool? HasReadyBatteries,
    double? Latitude, double? Longitude, double? RadiusKm, DateTime TelemetryCutoff, OperationalPolicyOptions Policy);
