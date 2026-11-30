using System.Net;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.HttpOverrides;
using Microsoft.Extensions.Configuration;

namespace DvaLabs.Agent24.Infrastructure.Security;

/// <summary>
/// Configuration de ForwardedHeaders. L'adresse du client (rate limiting, journaux) ne doit venir de X-Forwarded-For
/// que si la requête arrive d'un proxy de confiance, sinon n'importe qui peut usurper son IP.
/// Section « ForwardedHeaders » : <c>KnownProxies</c> (adresses IP) et <c>KnownIPNetworks</c> (CIDR, ex. 10.0.0.0/8),
/// en liste ou en texte séparé par des virgules (ForwardedHeaders__KnownProxies=10.0.0.5,10.0.0.6).
/// </summary>
public static class ForwardedHeadersSetup
{
    public const string SectionName = "ForwardedHeaders";
    public const string KnownProxiesKey = "KnownProxies";
    public const string KnownIPNetworksKey = "KnownIPNetworks";

    /// <summary>
    /// Développement : permissif (Codespaces transmet l'adresse publique par son proxy). Production : seuls le bouclage
    /// (valeur par défaut d'ASP.NET Core) et les proxys/réseaux configurés sont crus ; sans configuration, les en-têtes
    /// transmis par une machine distante sont ignorés. Lève InvalidOperationException si une entrée est invalide.
    /// </summary>
    public static void Configure(ForwardedHeadersOptions options, IConfiguration section, bool isDevelopment)
    {
        if (isDevelopment)
        {
            options.ForwardedHeaders = ForwardedHeaders.XForwardedFor
                | ForwardedHeaders.XForwardedProto
                | ForwardedHeaders.XForwardedHost;
            options.KnownIPNetworks.Clear();
            options.KnownProxies.Clear();
            return;
        }

        // Pas de X-Forwarded-Host en production : le nom d'hôte attendu est celui du proxy.
        options.ForwardedHeaders = ForwardedHeaders.XForwardedFor | ForwardedHeaders.XForwardedProto;

        foreach (var text in ReadList(section, KnownProxiesKey))
        {
            if (!IPAddress.TryParse(text, out var address))
                throw new InvalidOperationException($"{SectionName}:{KnownProxiesKey} contient une adresse IP invalide.");
            options.KnownProxies.Add(address);
        }

        foreach (var text in ReadList(section, KnownIPNetworksKey))
        {
            if (!System.Net.IPNetwork.TryParse(text, out var network))
                throw new InvalidOperationException($"{SectionName}:{KnownIPNetworksKey} contient un réseau invalide (format attendu : 10.0.0.0/8).");
            options.KnownIPNetworks.Add(network);
        }
    }

    /// <summary>Vrai si au moins un proxy ou réseau est configuré (sert à avertir au démarrage en production).</summary>
    public static bool HasTrustedProxies(IConfiguration section) =>
        ReadList(section, KnownProxiesKey).Count > 0 || ReadList(section, KnownIPNetworksKey).Count > 0;

    private static List<string> ReadList(IConfiguration section, string key)
    {
        var node = section.GetSection(key);
        var items = new List<string>();

        if (!string.IsNullOrWhiteSpace(node.Value))
            items.AddRange(node.Value.Split(new[] { ',', ';' }, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries));

        foreach (var child in node.GetChildren())
        {
            if (!string.IsNullOrWhiteSpace(child.Value))
                items.Add(child.Value.Trim());
        }

        return items;
    }
}
