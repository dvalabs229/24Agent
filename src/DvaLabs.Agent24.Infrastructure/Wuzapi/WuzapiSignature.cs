using System.Security.Cryptography;
using System.Text;

namespace DvaLabs.Agent24.Infrastructure.Wuzapi;

/// <summary>HMAC-SHA256 (hexadécimal) du corps JSON brut, tel qu'envoyé par Wuzapi dans « x-hmac-signature ».</summary>
public static class WuzapiSignature
{
    public static string Compute(string key, ReadOnlySpan<byte> body) =>
        Convert.ToHexStringLower(HMACSHA256.HashData(Encoding.UTF8.GetBytes(key), body));

    public static bool IsValid(string key, ReadOnlySpan<byte> body, string? header)
    {
        if (string.IsNullOrWhiteSpace(header)) return false;

        var expected = Encoding.ASCII.GetBytes(Compute(key, body));
        var received = Encoding.ASCII.GetBytes(header.Trim().ToLowerInvariant());
        return CryptographicOperations.FixedTimeEquals(expected, received);
    }
}
