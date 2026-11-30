namespace DvaLabs.Agent24.Application.Abstractions;

/// <summary>
/// File d'attente des e-mails sortants (outbox). Les services (activation, réinitialisation) enfilent
/// leurs messages ici au lieu d'appeler <see cref="IEmailSender"/> : l'envoi ne bloque pas la requête,
/// et une panne passagère du relais SMTP ne fait pas perdre le message (reprises automatiques).
/// </summary>
public interface IEmailOutbox
{
    /// <summary>
    /// Enregistre l'e-mail pour envoi différé (le worker l'envoie en quelques secondes). Ne touche pas au réseau.
    /// L'enregistrement passe par le DbContext du scope courant : les modifications en attente de l'appelant
    /// sont sauvegardées avec lui, et une transaction ouverte par l'appelant le couvre.
    /// Lève <see cref="ArgumentException"/> si le message est incomplet (destinataire, objet ou corps vide).
    /// </summary>
    Task EnqueueAsync(EmailMessage message, CancellationToken ct = default);
}
