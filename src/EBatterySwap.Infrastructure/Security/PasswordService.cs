using EBatterySwap.Application.Interfaces;
using Microsoft.AspNetCore.Identity;
using System.Security.Cryptography;
namespace EBatterySwap.Infrastructure.Security;
public sealed class PasswordService : IPasswordService
{
    private readonly PasswordHasher<object> hasher = new();
    private readonly object context = new();
    private readonly string dummyHash;
    public PasswordService() => dummyHash = hasher.HashPassword(context, Convert.ToBase64String(RandomNumberGenerator.GetBytes(32)));
    public string Hash(string password) => hasher.HashPassword(context, password);
    public bool Verify(string? hash, string password)
    {
        try
        {
            var result = hasher.VerifyHashedPassword(context, hash ?? dummyHash, password);
            return hash is not null && result != PasswordVerificationResult.Failed;
        }
        catch (FormatException)
        {
            hasher.VerifyHashedPassword(context, dummyHash, password);
            return false;
        }
    }
}
