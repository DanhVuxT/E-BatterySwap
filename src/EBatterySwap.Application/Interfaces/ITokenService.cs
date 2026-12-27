using EBatterySwap.Domain.Entities;
namespace EBatterySwap.Application.Interfaces;
public sealed record AccessToken(string AccessTokenValue, DateTime ExpiresAt);
public interface ITokenService { AccessToken Issue(User user); }
