using System.Buffers.Text;
using System.Security.Cryptography;
using System.Text;

namespace Ssomac.Api.Services;

public static class RefreshTokens
{
    public static (string Token, string Hash) Generar()
    {
        var token = Base64Url.EncodeToString(RandomNumberGenerator.GetBytes(32));
        return (token, Hash(token));
    }

    public static string Hash(string token) =>
        Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(token))).ToLowerInvariant();
}