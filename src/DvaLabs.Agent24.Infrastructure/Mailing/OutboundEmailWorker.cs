using DvaLabs.Agent24.Application.Abstractions;
using DvaLabs.Agent24.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace DvaLabs.Agent24.Infrastructure.Mailing;

/// <summary>Bilan d'un passage du worker : envoyés, reportés (nouvelle tentative prévue), abandonnés.</summary>
public sealed record OutboundBatchResult(int Sent, int Retried, int Abandoned)
{
    public int Total => Sent + Retried + Abandoned;
}

/// <summary>
/// Envoie en continu les e-mails de l'outbox (même schéma que l'ancien worker des événements entrants, ADR-011/015).
/// Sondage toutes les 2 secondes ; 5 tentatives au plus avec une attente croissante ; seules les pannes
/// temporaires sont rejouées, les autres échecs abandonnent tout de suite. Après envoi (ou abandon), le corps
/// est vidé car il peut contenir un code ; la ligne est purgée au bout de quelques jours.
/// Un seul worker par application : pas de verrouillage entre instances (même limite que la boîte de réception).
/// Garantie « au moins une fois » : si la base tombe juste après un envoi réussi, l'e-mail peut partir deux fois.
/// Règle de confidentialité : ni adresse, ni objet, ni contenu dans les journaux ou LastError.
/// </summary>
public sealed class OutboundEmailWorker(
    IServiceScopeFactory scopes,
    TimeProvider clock,
    ILogger<OutboundEmailWorker> logger) : BackgroundService
{
    public const int MaxAttempts = 5;
    /// <summary>Durée de conservation d'une ligne envoyée ou abandonnée (diagnostic), avant purge.</summary>
    public static readonly TimeSpan RetentionPeriod = TimeSpan.FromDays(7);

    private const int BatchSize = 20;
    private static readonly TimeSpan IdleDelay = TimeSpan.FromSeconds(2);
    private static readonly TimeSpan ErrorDelay = TimeSpan.FromSeconds(5);
    private static readonly TimeSpan PurgeInterval = TimeSpan.FromHours(1);

    // Attente avant la tentative suivante, selon le nombre d'échecs. Le total (~16 min) reste proche de la
    // validité d'un code d'activation (15 min) ; au-delà, l'utilisateur redemande un code.
    private static readonly TimeSpan[] RetryDelays =
    [
        TimeSpan.FromSeconds(15),
        TimeSpan.FromMinutes(1),
        TimeSpan.FromMinutes(5),
        TimeSpan.FromMinutes(10),
    ];

    private enum SendOutcome { Skipped, Sent, Retried, Abandoned }

    private DateTimeOffset _lastPurge = DateTimeOffset.MinValue;

    /// <summary>Attente avant la tentative suivante après <paramref name="failedAttempts"/> échec(s) (au moins 1).</summary>
    public static TimeSpan RetryDelay(int failedAttempts) =>
        RetryDelays[Math.Clamp(failedAttempts, 1, RetryDelays.Length) - 1];

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        while (!stoppingToken.IsCancellationRequested)
        {
            var delay = IdleDelay;
            try
            {
                await PurgeIfDueAsync(stoppingToken);
                var result = await RunOnceAsync(stoppingToken);
                if (result.Total >= BatchSize) continue; // le lot était plein : il y en a peut-être d'autres
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                return;
            }
            catch (Exception ex)
            {
                logger.LogError(ex, "La boucle d'envoi des e-mails a échoué.");
                delay = ErrorDelay;
            }

            try
            {
                await Task.Delay(delay, stoppingToken);
            }
            catch (OperationCanceledException)
            {
                return;
            }
        }
    }

    /// <summary>Envoie les e-mails échus (jamais envoyés ni abandonnés, échéance atteinte). Public pour les tests.</summary>
    public async Task<OutboundBatchResult> RunOnceAsync(CancellationToken ct)
    {
        List<Guid> due;
        await using (var scope = scopes.CreateAsyncScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            var now = clock.GetUtcNow();
            // Tri par Id (UUID v7 : ordre de mise en file).
            due = await db.OutboundEmails.AsNoTracking()
                .Where(e => e.SentAt == null && e.AbandonedAt == null && e.NextAttemptAt <= now)
                .OrderBy(e => e.Id)
                .Select(e => e.Id)
                .Take(BatchSize)
                .ToListAsync(ct);
        }

        int sent = 0, retried = 0, abandoned = 0;
        foreach (var id in due)
        {
            ct.ThrowIfCancellationRequested();

            // Un e-mail = un scope : un échec n'affecte pas les suivants.
            await using var scope = scopes.CreateAsyncScope();
            switch (await SendOneAsync(scope.ServiceProvider, id, ct))
            {
                case SendOutcome.Sent: sent++; break;
                case SendOutcome.Retried: retried++; break;
                case SendOutcome.Abandoned: abandoned++; break;
            }
        }
        return new OutboundBatchResult(sent, retried, abandoned);
    }

    /// <summary>Supprime les e-mails envoyés ou abandonnés depuis plus de <see cref="RetentionPeriod"/>. Renvoie le nombre de lignes supprimées.</summary>
    public async Task<int> PurgeAsync(CancellationToken ct)
    {
        await using var scope = scopes.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var cutoff = clock.GetUtcNow() - RetentionPeriod;
        return await db.OutboundEmails
            .Where(e => (e.SentAt != null && e.SentAt < cutoff) || (e.AbandonedAt != null && e.AbandonedAt < cutoff))
            .ExecuteDeleteAsync(ct);
    }

    private async Task PurgeIfDueAsync(CancellationToken ct)
    {
        var now = clock.GetUtcNow();
        if (now - _lastPurge < PurgeInterval) return;
        _lastPurge = now; // en cas d'échec, nouvel essai dans une heure : la purge ne doit pas gêner l'envoi

        try
        {
            var purged = await PurgeAsync(ct);
            if (purged > 0) logger.LogInformation("{Count} ancien(s) e-mail(s) purgé(s).", purged);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            logger.LogError(ex, "La purge des anciens e-mails a échoué.");
        }
    }

    private async Task<SendOutcome> SendOneAsync(IServiceProvider services, Guid id, CancellationToken ct)
    {
        var db = services.GetRequiredService<AppDbContext>();
        var sender = services.GetRequiredService<IEmailSender>();

        var email = await db.OutboundEmails.FirstOrDefaultAsync(e => e.Id == id, ct);
        if (email is null || !email.IsPending) return SendOutcome.Skipped;

        // Ne devrait jamais arriver (les corps ne sont vidés qu'à la fin) : on abandonne plutôt que de boucler.
        if (email.HtmlBody is null || email.TextBody is null)
        {
            email.Abandon("BodyMissing", clock.GetUtcNow());
            await db.SaveChangesAsync(CancellationToken.None);
            logger.LogError("E-mail {EmailId} abandonné : corps absent.", id);
            return SendOutcome.Abandoned;
        }

        string? failure = null;
        var retryable = false;
        try
        {
            await sender.SendAsync(new EmailMessage(email.Recipient, email.Subject, email.HtmlBody, email.TextBody), ct);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            throw; // arrêt de l'application : l'e-mail reste en attente, sans échec compté
        }
        catch (EmailSendException ex)
        {
            failure = ex.Kind.ToString();
            retryable = ex.IsTransient;
        }
        catch (Exception ex)
        {
            // Erreur inattendue : on ne garde que son type (son message peut citer l'adresse).
            failure = ex.GetType().Name;
            retryable = true;
        }

        var now = clock.GetUtcNow();
        if (failure is null)
            email.MarkSent(now);
        else if (retryable)
            email.RecordFailure(failure, now, MaxAttempts, RetryDelay(email.Attempts + 1));
        else
            email.Abandon(failure, now);

        try
        {
            // Pas de jeton d'annulation : le message est peut-être déjà parti, il faut en garder la trace.
            await db.SaveChangesAsync(CancellationToken.None);
        }
        catch (Exception ex) when (failure is null)
        {
            logger.LogError(ex, "E-mail {EmailId} envoyé, mais son état n'a pas pu être enregistré : il sera renvoyé (doublon possible).", id);
            throw;
        }

        if (failure is null)
        {
            logger.LogInformation("E-mail {EmailId} envoyé.", id);
            return SendOutcome.Sent;
        }
        if (email.IsAbandoned)
        {
            logger.LogError("E-mail {EmailId} abandonné après {Attempts} tentative(s) : {Error}.", id, email.Attempts, failure);
            return SendOutcome.Abandoned;
        }
        logger.LogWarning("E-mail {EmailId} : échec ({Error}), tentative {Attempts}/{Max}, nouvel essai à {NextAttemptAt:O}.",
            id, failure, email.Attempts, MaxAttempts, email.NextAttemptAt);
        return SendOutcome.Retried;
    }
}
