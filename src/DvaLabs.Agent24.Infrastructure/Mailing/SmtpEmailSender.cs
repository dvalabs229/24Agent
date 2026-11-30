using System.Net.Sockets;
using DvaLabs.Agent24.Application.Abstractions;
using DvaLabs.Agent24.Infrastructure.Options;
using MailKit;
using MailKit.Net.Smtp;
using MailKit.Security;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using MimeKit;
using MimeKit.Utils;

namespace DvaLabs.Agent24.Infrastructure.Mailing;

/// <summary>
/// Envoi SMTP via MailKit (relais Brevo en production, Mailpit en développement).
/// Une connexion par e-mail : le volume est faible et l'outbox (A2.2) réessaie en cas d'échec.
/// Règle de confidentialité : ni destinataire, ni objet, ni corps, ni réponse du serveur dans les journaux
/// (le corps peut contenir un code ; la réponse SMTP peut citer l'adresse). Les exceptions de MailKit ne
/// sont donc pas chaînées : seuls leur type et le code SMTP sont conservés.
/// </summary>
public sealed class SmtpEmailSender : IEmailSender
{
    private const int MaxSubjectLength = 255;

    private readonly IOptions<EmailOptions> _options;
    private readonly ILogger<SmtpEmailSender> _logger;
    private readonly TimeProvider _clock;

    public SmtpEmailSender(IOptions<EmailOptions> options, ILogger<SmtpEmailSender> logger, TimeProvider clock)
    {
        _options = options;
        _logger = logger;
        _clock = clock;
    }

    public async Task SendAsync(EmailMessage message, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(message);

        // Validation à l'envoi (et non au démarrage) : l'application démarre sans réglages e-mail,
        // l'échec est typé et visible côté outbox.
        var options = _options.Value;
        var errors = options.Validate();
        if (errors.Count > 0)
        {
            _logger.LogError("Configuration e-mail invalide : {Problems}", string.Join(" ", errors));
            throw new EmailSendException(EmailFailureKind.Configuration, "La configuration e-mail est invalide : " + string.Join(" ", errors));
        }

        var mime = BuildMessage(options, message, _clock.GetUtcNow());

        // Délai global en plus du délai réseau de MailKit : borne la durée totale d'un envoi.
        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(ct);
        deadline.CancelAfter(TimeSpan.FromSeconds(options.TimeoutSeconds * 2));
        var token = deadline.Token;

        using var client = new SmtpClient { Timeout = options.TimeoutSeconds * 1000 };
        try
        {
            await client.ConnectAsync(
                options.Host.Trim(),
                options.Port,
                options.UseStartTls ? SecureSocketOptions.StartTls : SecureSocketOptions.None,
                token);

            if (options.HasCredentials)
                await client.AuthenticateAsync(options.User, options.Password, token);

            await client.SendAsync(mime, token);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            // Annulation demandée par l'appelant (arrêt de l'application) : on la laisse remonter telle quelle.
            throw;
        }
        catch (Exception ex)
        {
            var mapped = Map(ex);
            if (mapped is null)
                throw;

            _logger.LogWarning("Échec d'envoi d'e-mail : {Kind} ({Detail})", mapped.Kind, Describe(ex));
            throw mapped;
        }

        // Le message est parti : une erreur de fermeture ne doit pas le faire rejouer (doublon de code).
        try
        {
            await client.DisconnectAsync(true, CancellationToken.None);
        }
        catch (Exception)
        {
            // Sans conséquence : la connexion est libérée à la destruction du client.
        }

        _logger.LogInformation("E-mail envoyé.");
    }

    /// <summary>Valide le message et construit le MIME (multipart/alternative texte + HTML).</summary>
    public static MimeMessage BuildMessage(EmailOptions options, EmailMessage message, DateTimeOffset now)
    {
        if (!EmailAddressParser.TryParse(message.To, out var to) || to is null)
            throw Invalid("Le destinataire est absent ou invalide.");
        if (string.IsNullOrWhiteSpace(message.Subject)
            || message.Subject.Length > MaxSubjectLength
            || message.Subject.Any(char.IsControl))
            throw Invalid("L'objet est absent, trop long ou contient des sauts de ligne.");
        if (string.IsNullOrWhiteSpace(message.HtmlBody) || string.IsNullOrWhiteSpace(message.TextBody))
            throw Invalid("Les corps HTML et texte sont obligatoires.");
        if (!EmailAddressParser.TryParse(options.FromAddress, out var from) || from is null)
            throw new EmailSendException(EmailFailureKind.Configuration, "Email:FromAddress doit être une adresse e-mail valide.");

        var fromName = string.IsNullOrWhiteSpace(options.FromName) ? null : options.FromName.Trim();

        var mime = new MimeMessage();
        mime.From.Add(new MailboxAddress(fromName, from.Address));
        mime.To.Add(new MailboxAddress((string?)null, to.Address));
        mime.Subject = message.Subject;
        mime.Date = now;
        mime.MessageId = MimeUtils.GenerateMessageId();
        mime.Body = new BodyBuilder { TextBody = message.TextBody, HtmlBody = message.HtmlBody }.ToMessageBody();
        return mime;
    }

    private static EmailSendException Invalid(string reason) => new(EmailFailureKind.InvalidMessage, reason);

    /// <summary>Traduit une exception réseau/SMTP en erreur typée ; null si l'exception est inattendue.</summary>
    private static EmailSendException? Map(Exception ex) => ex switch
    {
        MailKit.Security.AuthenticationException or SaslException
            => new EmailSendException(EmailFailureKind.Authentication, "Le serveur SMTP a refusé l'authentification."),
        SslHandshakeException or System.Security.Authentication.AuthenticationException
            => new EmailSendException(EmailFailureKind.Configuration, "La connexion TLS avec le serveur SMTP a échoué."),
        SmtpCommandException cmd when (int)cmd.StatusCode is 530 or 534 or 535
            => new EmailSendException(EmailFailureKind.Authentication, "Le serveur SMTP exige une authentification valide."),
        SmtpCommandException cmd when (int)cmd.StatusCode >= 500
            => new EmailSendException(EmailFailureKind.Permanent, "Le serveur SMTP a refusé le message définitivement."),
        SmtpCommandException
            => new EmailSendException(EmailFailureKind.Transient, "Le serveur SMTP a refusé le message temporairement."),
        // Délai dépassé (jeton interne) ou coupure réseau : on pourra réessayer.
        OperationCanceledException or TimeoutException or IOException or SocketException
            or SmtpProtocolException or ServiceNotConnectedException
            => new EmailSendException(EmailFailureKind.Transient, "Le serveur SMTP est injoignable ou n'a pas répondu à temps."),
        _ => null,
    };

    /// <summary>Détail sûr à journaliser : type de l'exception et code SMTP, jamais son message.</summary>
    private static string Describe(Exception ex) => ex is SmtpCommandException cmd
        ? $"{ex.GetType().Name}, SMTP {(int)cmd.StatusCode}, {cmd.ErrorCode}"
        : ex.GetType().Name;
}
