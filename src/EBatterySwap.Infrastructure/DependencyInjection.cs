using EBatterySwap.Infrastructure.Persistence;
using EBatterySwap.Infrastructure.Persistence.Repositories;
using EBatterySwap.Infrastructure.Security;
using EBatterySwap.Application.Interfaces;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using EBatterySwap.Infrastructure.BackgroundJobs;
using Microsoft.AspNetCore.DataProtection;

namespace EBatterySwap.Infrastructure;

public static class DependencyInjection
{
    public static IServiceCollection AddInfrastructure(
        this IServiceCollection services,
        IConfiguration configuration)
    {
        var connectionString = configuration.GetConnectionString("DefaultConnection");

        if (string.IsNullOrWhiteSpace(connectionString))
        {
            throw new InvalidOperationException(
                "Connection string 'DefaultConnection' was not found. " +
                "Set it with the ConnectionStrings__DefaultConnection environment variable " +
                "(Docker) or with user-secrets (dotnet run).");
        }

        services.AddDbContext<ApplicationDbContext>(options =>
            options.UseSqlServer(
                connectionString,
                sql => sql.EnableRetryOnFailure()));

        services.AddScoped<IUserRepository, UserRepository>();
        var protection = services.AddDataProtection().SetApplicationName("E-BatterySwap");
        if (configuration["DataProtection:KeyPath"] is { Length: > 0 } keyPath)
            protection.PersistKeysToFileSystem(new DirectoryInfo(keyPath));
        services.AddScoped<IAccountRecovery, AccountRecovery>();
        services.AddScoped<AccountMailDispatcher>();
        services.AddHostedService<AccountMailWorker>();
        services.AddScoped<IRoleRepository, RoleRepository>();
        services.AddScoped<IVehicleRepository, VehicleRepository>();
        services.AddScoped<IUnitOfWork, UnitOfWork>();
        services.AddScoped<IOperationAuditRepository, OperationAuditRepository>();
        services.AddScoped<IInventoryRepository, InventoryRepository>();
        services.AddScoped<IIdempotencyRepository, IdempotencyRepository>();
        services.AddScoped<IAssignmentRepository, AssignmentRepository>();
        services.AddScoped<IStationGatewayRepository, StationGatewayRepository>();
        services.AddScoped<ITelemetryRepository, TelemetryRepository>();
        services.AddScoped<ISwapRepository, SwapRepository>();
        services.AddScoped<IChargingRepository, ChargingRepository>();
        services.AddScoped<IMonitoringRepository, MonitoringRepository>();
        services.AddSingleton(TimeProvider.System);
        services.AddSingleton<IPasswordService, PasswordService>();
        services.AddScoped<ITokenService, TokenService>();
        services.AddScoped<AdminBootstrapper>();
        services.AddScoped<DemoAccountSeeder>();
        services.AddScoped<StationKeyIssuer>();
        services.AddScoped<StationEventProcessor>();
        services.AddHostedService<StationEventWorker>();
        services.AddScoped<MonitoringSweep>();
        services.AddHostedService<MonitoringSweepWorker>();
        services.AddScoped<AutoChargingSweep>();
        services.AddHostedService<AutoChargingWorker>();
        return services;
    }
}
