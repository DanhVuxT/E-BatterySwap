using EBatterySwap.Application.Common.Exceptions;
using EBatterySwap.Application.Interfaces;
namespace EBatterySwap.API.Security;
public sealed class CurrentUser(IHttpContextAccessor accessor) : ICurrentUser
{
    public long UserId => long.TryParse(accessor.HttpContext?.User.FindFirst("sub")?.Value, out var id) && id > 0
        ? id : throw new UnauthorizedException();
}
