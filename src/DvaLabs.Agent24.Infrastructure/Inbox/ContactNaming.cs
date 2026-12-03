namespace DvaLabs.Agent24.Infrastructure.Inbox;

internal static class ContactNaming
{
    /// <summary>Nom affiché dans la console : le nom connu, sinon le numéro, sinon un libellé neutre.</summary>
    public static string DisplayName(string? displayName, string? phone) =>
        !string.IsNullOrWhiteSpace(displayName) ? displayName : phone ?? "Contact inconnu";
}
