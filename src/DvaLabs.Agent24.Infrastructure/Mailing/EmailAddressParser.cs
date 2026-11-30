using MimeKit;

namespace DvaLabs.Agent24.Infrastructure.Mailing;

/// <summary>
/// Validation stricte d'une adresse simple (« nom@domaine »). On refuse les formes « Nom &lt;adresse&gt; »,
/// les listes et tout caractère de contrôle, pour empêcher l'injection d'en-têtes ou de destinataires.
/// </summary>
internal static class EmailAddressParser
{
    private const int MaxLength = 254;

    public static bool TryParse(string? value, out MailboxAddress? address)
    {
        address = null;
        if (string.IsNullOrWhiteSpace(value))
            return false;

        var text = value.Trim();
        if (text.Length > MaxLength || text.Any(c => char.IsControl(c) || char.IsWhiteSpace(c) || c is '<' or '>' or ',' or ';' or '"'))
            return false;
        if (!MailboxAddress.TryParse(text, out var parsed) || parsed is null)
            return false;
        // L'adresse analysée doit être exactement le texte fourni et contenir un domaine.
        if (!string.Equals(parsed.Address, text, StringComparison.Ordinal) || !text.Contains('@'))
            return false;

        address = parsed;
        return true;
    }
}
