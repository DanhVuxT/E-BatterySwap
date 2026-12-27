using Microsoft.Extensions.DependencyInjection;
using FluentValidation;
using EBatterySwap.Application.Features.Auth;
using EBatterySwap.Application.Features.Users;
using EBatterySwap.Application.Features.Vehicles;
using EBatterySwap.Application.Features.Inventory;
using EBatterySwap.Application.Features.Assignments;
using EBatterySwap.Application.Features.Simulator;
using EBatterySwap.Application.Features.Telemetry;
using EBatterySwap.Application.Features.Swaps;
using EBatterySwap.Application.Features.Charging;
using EBatterySwap.Application.Features.Monitoring;

namespace EBatterySwap.Application;

public static class DependencyInjection
{
    public static IServiceCollection AddApplication(this IServiceCollection services)
    {
        services.AddValidatorsFromAssemblyContaining<AuthService>();
        services.AddScoped<AuthService>();
        services.AddScoped<UserService>();
        services.AddScoped<VehicleService>();
        services.AddScoped<StationService>();
        services.AddScoped<BatteryService>();
        services.AddScoped<AssignmentService>();
        services.AddScoped<StationGatewayService>();
        services.AddScoped<StationEventInboxService>();
        services.AddScoped<TelemetryService>();
        services.AddScoped<SwapService>();
        services.AddScoped<ChargingService>();
        services.AddScoped<MonitoringService>();
        return services;
    }
}
