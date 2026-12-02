using System.Text.RegularExpressions;
using DvaLabs.Agent24.Application.Abstractions;

namespace DvaLabs.Agent24.Web.Tests.Support;

/// <summary>
/// Remplace l'expéditeur SMTP : garde les messages envoyés pour que les tests y lisent codes et liens.
/// Les e-mails passent d'abord par l'outbox : ils n'arrivent ici qu'après <see cref="Agent24WebFactory.FlushEmailsAsync"/>.
/// </summary>
public sealed class FakeEmailSender : IEmailSender
{
    // Le code d'activation est écrit seul sur une ligne dans le texte brut du message.
    private static readonly Regex SixDigits = new(@"(?<!\d)\d{6}(?!\d)");

    // Le lien de réinitialisation est écrit seul sur une ligne du texte brut (bouton + lien en clair).
    private static readonly Regex ResetLink = new(@"https?://\S*reset-password\?\S+");

    private readonly object _gate = new();
    private readonly List<EmailMessage> _sent = [];

    public IReadOnlyList<EmailMessage> Sent
    {
        get
        {
            lock (_gate)
                return _sent.ToArray();
        }
    }

    public Task SendAsync(EmailMessage message, CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        lock (_gate)
            _sent.Add(message);
        return Task.CompletedTask;
    }

    /// <summary>Messages envoyés à cette adresse (casse ignorée), du plus ancien au plus récent.</summary>
    public IReadOnlyList<EmailMessage> SentTo(string address) =>
        Sent.Where(m => string.Equals(m.To, address, StringComparison.OrdinalIgnoreCase)).ToArray();

    /// <summary>Le lien de réinitialisation du dernier e-mail qui en contient un pour cette adresse, ou null.</summary>
    public Uri? LastResetLinkFor(string address)
    {
        var messages = SentTo(address);
        for (var i = messages.Count - 1; i >= 0; i--)
        {
            var match = ResetLink.Match(messages[i].TextBody);
            if (match.Success && Uri.TryCreate(match.Value, UriKind.Absolute, out var link))
                return link;
        }

        return null;
    }

    /// <summary>Nombre d'e-mails reçus par cette adresse qui contiennent un lien de réinitialisation.</summary>
    public int CountResetLinksFor(string address) => SentTo(address).Count(m => ResetLink.IsMatch(m.TextBody));

    /// <summary>Le code à 6 chiffres du dernier e-mail d'activation reçu par cette adresse, ou null s'il n'y en a pas.</summary>
    public string? LastActivationCodeFor(string address)
    {
        var messages = SentTo(address);
        for (var i = messages.Count - 1; i >= 0; i--)
        {
            // Filtre sur l'objet : un lien de réinitialisation peut contenir six chiffres de suite par hasard.
            if (!messages[i].Subject.Contains("activation", StringComparison.OrdinalIgnoreCase))
                continue;

            var match = SixDigits.Match(messages[i].TextBody);
            if (match.Success)
                return match.Value;
        }

        return null;
    }
}
