namespace DvaLabs.Agent24.Infrastructure.Inbox;

internal static class ContactNaming
{
    private const string PhoneServer = "@s.whatsapp.net";

    /// <summary>Numéro lisible (« +2296… ») si l'identifiant est un numéro WhatsApp classique, sinon null.</summary>
    public static string? Phone(string externalId)
    {
        if (!externalId.EndsWith(PhoneServer, StringComparison.Ordinal)) return null;
        var user = externalId[..^PhoneServer.Length];
        return user.Length > 0 && user.All(char.IsDigit) ? "+" + user : null;
    }

    public static string DisplayName(string? displayName, string externalId) =>
        !string.IsNullOrWhiteSpace(displayName) ? displayName : Phone(externalId) ?? "Contact inconnu";
}
