using System.Net;
using System.Net.Sockets;

namespace DvaLabs.Agent24.Infrastructure.Auth;

/// <summary>
/// Clé de limitation dérivée d'une adresse IP. IPv4 : l'adresse ; IPv6 : le préfixe /64 (un abonné reçoit un /64 entier,
/// limiter l'adresse seule serait contourné en changeant les 64 derniers bits).
/// </summary>
public static class ClientAddress
{
    public const string Unknown = "inconnue";

    public static string Key(IPAddress? address)
    {
        if (address is null) return Unknown;
        if (address.IsIPv4MappedToIPv6) address = address.MapToIPv4();
        if (address.AddressFamily == AddressFamily.InterNetwork) return address.ToString();

        Span<byte> bytes = stackalloc byte[16];
        if (!address.TryWriteBytes(bytes, out _)) return address.ToString();
        return Convert.ToHexString(bytes[..8]).ToLowerInvariant() + "/64";
    }

    /// <summary>Variante pour une adresse reçue en texte (HttpContext.Connection.RemoteIpAddress converti, test, etc.).</summary>
    public static string Key(string? address)
    {
        if (string.IsNullOrWhiteSpace(address)) return Unknown;
        var text = address.Trim();
        if (IPAddress.TryParse(text, out var parsed)) return Key(parsed);
        // Valeur inattendue : on la garde bornée plutôt que de la confondre avec « inconnue ».
        return "brut:" + (text.Length > 64 ? text[..64] : text).ToLowerInvariant();
    }
}
