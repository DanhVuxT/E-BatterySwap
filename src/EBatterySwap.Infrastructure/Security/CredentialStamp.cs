using System.Security.Cryptography;
using System.Text;
namespace EBatterySwap.Infrastructure.Security;
// The stamp changes whenever the salted password hash changes. It contains no plaintext password.
public static class CredentialStamp
{
    public static string For(string passwordHash) => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(passwordHash)));
}
