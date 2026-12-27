using EBatterySwap.API.Extensions;
using EBatterySwap.Application;
using EBatterySwap.Infrastructure;
using EBatterySwap.API.Security;
using EBatterySwap.API.Serialization;
using System.Text.Json.Serialization;
using System.Threading.RateLimiting;
using Microsoft.AspNetCore.RateLimiting;
using EBatterySwap.Application.Common.Policy;

var builder = WebApplication.CreateBuilder(args);

builder.Services.AddControllers().AddJsonOptions(options =>
{
    options.JsonSerializerOptions.Converters.Add(new JsonStringEnumConverter(allowIntegerValues: false));
    options.JsonSerializerOptions.Converters.Add(new UtcDateTimeConverter());
    options.JsonSerializerOptions.UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow;
    options.JsonSerializerOptions.RespectRequiredConstructorParameters = true;
});
builder.Services.AddOpenApi(options => options.AddDocumentTransformer<CoreOpenApiTransformer>());
var simulatorOrigins = builder.Configuration.GetSection("SimulatorCors:AllowedOrigins").Get<string[]>() ?? [];
if (simulatorOrigins.Length > 0)
    builder.Services.AddCors(options => options.AddPolicy("SimulatorWeb", policy => policy
        .WithOrigins(simulatorOrigins).WithMethods("GET", "POST")
        .WithHeaders("Content-Type", "X-Station-Key-Id", "X-Station-Secret")));

builder.Services.AddApiServices();
builder.Services.AddOptions<OperationalPolicyOptions>()
    .Bind(builder.Configuration.GetSection(OperationalPolicyOptions.SectionName))
    .Validate(x => x.IsValid(), "OperationalPolicy contains invalid limits.")
    .ValidateOnStart();
builder.Services.AddApplication();
builder.Services.AddInfrastructure(builder.Configuration);
builder.Services.AddCoreAuthentication(builder.Configuration);
builder.Services.AddRateLimiter(options =>
{
    options.RejectionStatusCode = StatusCodes.Status429TooManyRequests;
    options.OnRejected = (context, token) =>
    {
        if (context.Lease.TryGetMetadata(MetadataName.RetryAfter, out var wait))
            context.HttpContext.Response.Headers.RetryAfter = Math.Ceiling(wait.TotalSeconds).ToString(System.Globalization.CultureInfo.InvariantCulture);
        return ValueTask.CompletedTask;
    };
    options.AddPolicy("auth", context => RateLimitPartition.GetFixedWindowLimiter(
        context.Connection.RemoteIpAddress?.ToString() ?? "unknown", _ => new FixedWindowRateLimiterOptions
        {
            PermitLimit = builder.Configuration.GetValue<int?>("AuthRateLimit:PermitLimit") ?? 10,
            Window = TimeSpan.FromMinutes(1), QueueLimit = 0
        }));
});

var app = builder.Build();

if (args.Contains("--rotate-station-key", StringComparer.Ordinal))
{
    using var scope = app.Services.CreateScope();
    try
    {
        if (!long.TryParse(builder.Configuration["StationKey:StationId"], out var stationId))
            throw new InvalidOperationException("StationKey:StationId is required.");
        var (keyId, secret) = await scope.ServiceProvider
            .GetRequiredService<EBatterySwap.Infrastructure.Security.StationKeyIssuer>()
            .RotateAsync(stationId, CancellationToken.None);
        Console.Out.WriteLine($"Station key identifier: {keyId}");
        Console.Out.WriteLine($"Station secret (shown once): {secret}");
    }
    catch (Exception)
    {
        app.Logger.LogError("Station key rotation failed. Check StationKey:StationId and database access.");
        Environment.ExitCode = 1;
    }
    await app.DisposeAsync();
    return;
}

if (args.Contains("--bootstrap-admin", StringComparer.Ordinal))
{
    using var scope = app.Services.CreateScope();
    try
    {
        await scope.ServiceProvider.GetRequiredService<EBatterySwap.Infrastructure.Security.AdminBootstrapper>()
            .CreateAsync(builder.Configuration["BootstrapAdmin:Email"] ?? "",
                builder.Configuration["BootstrapAdmin:Password"] ?? "", CancellationToken.None);
        app.Logger.LogInformation("Admin bootstrap completed.");
    }
    catch (Exception)
    {
        app.Logger.LogError("Admin bootstrap failed. Check input validation, database access, role seed and existing account credentials.");
        Environment.ExitCode = 1;
    }
    await app.DisposeAsync();
    return;
}

if (app.Environment.IsDevelopment() && builder.Configuration.GetValue("DemoAccounts:Enabled", true))
{
    using var scope = app.Services.CreateScope();
    await scope.ServiceProvider.GetRequiredService<EBatterySwap.Infrastructure.Security.DemoAccountSeeder>()
        .EnsureCreatedAsync(CancellationToken.None);
    app.Logger.LogInformation("Development demo accounts initialized; existing accounts preserved.");
}

// Must be first so it catches errors from every later middleware.
app.UseExceptionHandler();
app.UseStatusCodePages();

if (app.Environment.IsDevelopment())
{
    app.MapOpenApi();
}

// The container only listens on HTTP, so redirecting to HTTPS would break it.
var runningInContainer = string.Equals(
    Environment.GetEnvironmentVariable("DOTNET_RUNNING_IN_CONTAINER"),
    "true",
    StringComparison.OrdinalIgnoreCase);

if (!runningInContainer)
{
    app.UseHttpsRedirection();
}

app.UseRouting();
if (simulatorOrigins.Length > 0) app.UseCors("SimulatorWeb");
app.UseRateLimiter();
app.UseAuthentication();
app.UseAuthorization();
app.MapControllers();

app.Run();

public partial class Program;
