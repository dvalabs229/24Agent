using System.Security.Cryptography;
using System.Text;
using Microsoft.Extensions.Options;

namespace DvaLabs.Agent24.Infrastructure.Wuzapi;

/// <summary>
/// Un canal = une « instance » Wuzapi. Son nom, son token et sa clé HMAC sont déterministes
/// (dérivés du secret maître) : aucun secret n'est stocké dans la table Channels.
/// </summary>
public sealed class WuzapiInstanceKeys(IOptions<WuzapiOptions> options)
{
    public static string InstanceName(Guid channelId) => "a24-" + channelId.ToString("N");

    /// <summary>Token d'API de l'instance (header « token » côté Wuzapi).</summary>
    public string TokenFor(string instanceName) => Derive("token", instanceName);

    /// <summary>Clé de signature des webhooks de l'instance (header « x-hmac-signature »).</summary>
    public string HmacKeyFor(string instanceName) => Derive("hmac", instanceName);

    private string Derive(string purpose, string instanceName)
    {
        if (string.IsNullOrWhiteSpace(instanceName))
            throw new ArgumentException("Nom d'instance manquant.", nameof(instanceName));

        var secret = options.Value.InstanceSecret;
        if (string.IsNullOrWhiteSpace(secret) || secret.Length < 32)
            throw new InvalidOperationException("Wuzapi:InstanceSecret doit contenir au moins 32 caractères.");

        var mac = HMACSHA256.HashData(Encoding.UTF8.GetBytes(secret), Encoding.UTF8.GetBytes($"{purpose}:{instanceName}"));
        return Convert.ToHexStringLower(mac);
    }
}
