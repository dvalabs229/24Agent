using DvaLabs.Agent24.Domain;
using DvaLabs.Agent24.Domain.Entities;

namespace DvaLabs.Agent24.Infrastructure.Inbox;

/// <summary>
/// Déduit le téléphone d'un client de l'identifiant de son identité de canal, quand le canal en fournit un (ADR-018).
/// Isolé ici pour être testé seul : chaque nouveau canal ajoute sa règle sans toucher au traitement des messages.
/// </summary>
public static class IdentityPhone
{
    private const string WhatsAppUserServer = "@s.whatsapp.net";

    /// <summary>Numéro au format international (« +22961000000 »), ou null si l'identifiant n'en contient pas d'exploitable.</summary>
    public static string? FromExternalId(ChannelKind kind, string? externalId)
    {
        if (string.IsNullOrWhiteSpace(externalId)) return null;

        return kind switch
        {
            ChannelKind.WhatsApp => FromWhatsApp(externalId),
            _ => null
        };
    }

    private static string? FromWhatsApp(string externalId)
    {
        // Seuls les JID « utilisateur » portent un numéro : les groupes, les listes de diffusion et les identifiants masqués (@lid) n'en ont pas.
        if (!externalId.EndsWith(WhatsAppUserServer, StringComparison.Ordinal)) return null;

        var user = externalId[..^WhatsAppUserServer.Length];
        // Un appareil secondaire ajoute « :n » après le numéro (« 2296…:12@s.whatsapp.net ») : le numéro est ce qui précède.
        var colon = user.IndexOf(':');
        if (colon >= 0) user = user[..colon];

        if (user.Length == 0 || !user.All(char.IsAsciiDigit)) return null;

        // Même contrôle que le champ du client : un numéro hors bornes (trop court ou trop long) n'est pas retenu.
        var phone = "+" + user;
        return Customer.IsValidPhone(phone) ? phone : null;
    }
}
