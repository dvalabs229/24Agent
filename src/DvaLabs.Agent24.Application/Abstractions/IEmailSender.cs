namespace DvaLabs.Agent24.Application.Abstractions;

/// <summary>
/// E-mail à envoyer. Les deux corps sont obligatoires (multipart/alternative) : la version texte
/// sert aux clients sans HTML et améliore la délivrabilité.
/// </summary>
public sealed record EmailMessage(string To, string Subject, string HtmlBody, string TextBody)
{
    // Les corps peuvent contenir un code d'activation ou un lien : ils ne doivent jamais finir
    // dans un journal via ToString() ou une interpolation.
    public override string ToString() => nameof(EmailMessage) + " { contenu masqué }";
}

public interface IEmailSender
{
    /// <summary>
    /// Envoie un e-mail. En cas d'échec, lève <see cref="EmailSendException"/> (voir <see cref="EmailFailureKind"/>) ;
    /// l'annulation par <paramref name="ct"/> lève <see cref="OperationCanceledException"/>.
    /// </summary>
    Task SendAsync(EmailMessage message, CancellationToken ct = default);
}
