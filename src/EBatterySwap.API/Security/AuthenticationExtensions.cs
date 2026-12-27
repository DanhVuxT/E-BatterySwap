using System.Text;
using EBatterySwap.Application.Interfaces;
using EBatterySwap.Domain.Enums;
using EBatterySwap.Infrastructure.Security;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Authorization;
using Microsoft.Extensions.Options;
using Microsoft.IdentityModel.Tokens;
namespace EBatterySwap.API.Security;
public static class AuthenticationExtensions
{
    public static IServiceCollection AddCoreAuthentication(this IServiceCollection services, IConfiguration configuration)
    {
        services.AddHttpContextAccessor();
        services.AddScoped<ICurrentUser, CurrentUser>();
        services.AddOptions<JwtOptions>().Bind(configuration.GetSection("Jwt"))
            .Validate(x => Encoding.UTF8.GetByteCount(x.SigningKey) >= 32, "Jwt:SigningKey must contain at least 32 bytes.")
            .Validate(x => !string.IsNullOrWhiteSpace(x.Issuer) && !string.IsNullOrWhiteSpace(x.Audience), "JWT issuer and audience are required.")
            .Validate(x => x.LifetimeMinutes is >= 1 and <= 120, "JWT lifetime must be between 1 and 120 minutes.").ValidateOnStart();
        services.AddAuthentication(JwtBearerDefaults.AuthenticationScheme).AddJwtBearer();
        services.AddOptions<JwtBearerOptions>(JwtBearerDefaults.AuthenticationScheme)
            .Configure<IOptions<JwtOptions>>((options, settings) =>
            {
                var jwt = settings.Value;
                options.MapInboundClaims = false;
                options.TokenValidationParameters = new()
                {
                    ValidateIssuer = true, ValidIssuer = jwt.Issuer,
                    ValidateAudience = true, ValidAudience = jwt.Audience,
                    ValidateIssuerSigningKey = true, IssuerSigningKey = new SymmetricSecurityKey(Encoding.UTF8.GetBytes(jwt.SigningKey)),
                    ValidateLifetime = true, RequireExpirationTime = true, RequireSignedTokens = true,
                    ClockSkew = TimeSpan.Zero, NameClaimType = "sub", RoleClaimType = "role",
                    ValidAlgorithms = [SecurityAlgorithms.HmacSha256]
                };
                options.Events = new JwtBearerEvents
                {
                    OnTokenValidated = async context =>
                    {
                        var sessionId = context.Principal?.FindFirst("jti")?.Value;
                        if (string.IsNullOrEmpty(sessionId) || await context.HttpContext.RequestServices.GetRequiredService<IAccountRecovery>()
                            .IsRevokedAsync(sessionId, context.HttpContext.RequestAborted))
                        { context.Fail("Session revoked."); return; }
                        if (!long.TryParse(context.Principal?.FindFirst("sub")?.Value, out var id) || id <= 0)
                        { context.Fail("Invalid subject."); return; }
                        var repository = context.HttpContext.RequestServices.GetRequiredService<IUserRepository>();
                        var user = await repository.FindByIdAsync(id, context.HttpContext.RequestAborted);
                        if (user is null || user.Status != UserStatus.Active || !user.Role.IsActive ||
                            user.Role.RoleCode != context.Principal?.FindFirst("role")?.Value ||
                            CredentialStamp.For(user.PasswordHash) != context.Principal?.FindFirst("credential")?.Value)
                            context.Fail("Account or role is no longer valid.");
                    }
                };
            });
        services.AddAuthorization(options => options.FallbackPolicy = new AuthorizationPolicyBuilder().RequireAuthenticatedUser().Build());
        return services;
    }
}
