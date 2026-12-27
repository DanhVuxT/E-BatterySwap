using System.IdentityModel.Tokens.Jwt;
using System.Security.Claims;
using System.Text;
using EBatterySwap.Application.Interfaces;
using EBatterySwap.Domain.Entities;
using Microsoft.Extensions.Options;
using Microsoft.IdentityModel.Tokens;
namespace EBatterySwap.Infrastructure.Security;
public sealed class TokenService(IOptions<JwtOptions> options) : ITokenService
{
    public AccessToken Issue(User user)
    {
        var settings = options.Value;
        var now = DateTime.UtcNow;
        var expires = now.AddMinutes(settings.LifetimeMinutes);
        var token = new JwtSecurityToken(settings.Issuer, settings.Audience,
            [new Claim("sub", user.UserId.ToString(System.Globalization.CultureInfo.InvariantCulture)),
             new Claim("role", user.Role.RoleCode), new Claim("credential", CredentialStamp.For(user.PasswordHash)), new Claim("jti", Guid.NewGuid().ToString("N"))],
            now, expires, new SigningCredentials(new SymmetricSecurityKey(Encoding.UTF8.GetBytes(settings.SigningKey)), SecurityAlgorithms.HmacSha256));
        return new(new JwtSecurityTokenHandler().WriteToken(token), expires);
    }
}
