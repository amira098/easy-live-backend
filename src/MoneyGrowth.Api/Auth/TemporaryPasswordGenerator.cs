using System.Buffers.Text;
using System.Security.Cryptography;

namespace MoneyGrowth.Api.Auth;

public static class TemporaryPasswordGenerator
{
    public static string Generate()
    {
        string random = Base64Url.EncodeToString(RandomNumberGenerator.GetBytes(24));
        return $"Tmp!{random}A1";
    }
}
