using DvaLabs.Agent24.Application.Abstractions;
using DvaLabs.Agent24.Domain.Entities;
using DvaLabs.Agent24.Infrastructure.Persistence;

namespace DvaLabs.Agent24.Infrastructure.Mailing;

/// <summary>
/// Met les e-mails en file dans la table OutboundEmails ; <see cref="OutboundEmailWorker"/> les envoie.
/// Aucun tenant requis : l'activation et le mot de passe oublié ont lieu avant toute connexion.
/// </summary>
public sealed class EmailOutbox(AppDbContext db, TimeProvider clock) : IEmailOutbox
{
    public async Task EnqueueAsync(EmailMessage message, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(message);

        // Échéance = maintenant : le worker l'envoie au prochain sondage (environ 2 secondes).
        db.OutboundEmails.Add(new OutboundEmail(
            message.To, message.Subject, message.HtmlBody, message.TextBody, clock.GetUtcNow()));
        await db.SaveChangesAsync(ct);
    }
}
