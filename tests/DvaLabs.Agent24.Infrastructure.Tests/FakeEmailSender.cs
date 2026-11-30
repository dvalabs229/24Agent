using DvaLabs.Agent24.Application.Abstractions;

namespace DvaLabs.Agent24.Infrastructure.Tests;

/// <summary>
/// Faux expéditeur pour les tests des services qui envoient des e-mails : garde les messages envoyés,
/// et peut simuler un échec typé.
/// </summary>
public sealed class FakeEmailSender : IEmailSender
{
    private readonly List<EmailMessage> _sent = [];

    public IReadOnlyList<EmailMessage> Sent => _sent;

    /// <summary>Si renseigné, SendAsync lève cette erreur (le message n'est alors pas enregistré).</summary>
    public EmailFailureKind? FailWith { get; set; }

    public Task SendAsync(EmailMessage message, CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        if (FailWith is { } kind)
            throw new EmailSendException(kind, "Échec simulé.");

        _sent.Add(message);
        return Task.CompletedTask;
    }
}
