using DvaLabs.Agent24.Application.Abstractions;
using DvaLabs.Agent24.Application.Auth;
using DvaLabs.Agent24.Domain;
using DvaLabs.Agent24.Domain.Entities;
using DvaLabs.Agent24.Infrastructure.Persistence;

namespace DvaLabs.Agent24.Infrastructure.Auth;

/// <summary>
/// Émet un code d'activation : génère, hache, enregistre et met l'e-mail en file. Partagé par l'inscription, le renvoi et
/// le changement d'adresse. L'enregistrement passe par le DbContext du scope : la sauvegarde faite par l'outbox couvre
/// donc la ligne du code ET l'e-mail ensemble, et une transaction ouverte par l'appelant les englobe.
/// Le code en clair n'existe que dans cette méthode, le temps de construire le message : jamais journalisé.
/// </summary>
public sealed class ActivationCodeIssuer(
    AppDbContext db,
    CodeHasher hasher,
    IEmailTemplates templates,
    IEmailOutbox outbox,
    TimeProvider clock)
{
    /// <summary>Premier code d'un compte (aucune ligne n'existe encore).</summary>
    public async Task IssueFirstAsync(ApplicationUser user, CancellationToken ct)
    {
        var code = CodeHasher.GenerateCode();
        var hash = hasher.Hash(AuthCodePurpose.Activation, user.Id, code);
        db.AuthCodes.Add(new AuthCode(user.Id, AuthCodePurpose.Activation, hash, clock.GetUtcNow(), ActivationCodePolicy.Validity));
        await EnqueueAsync(user, code, ct);
    }

    /// <summary>Remplace le code existant (<paramref name="current"/> doit être suivi par le DbContext) : l'ancien est invalidé.</summary>
    public async Task ReissueAsync(ApplicationUser user, AuthCode current, CancellationToken ct)
    {
        var code = CodeHasher.GenerateCode();
        var hash = hasher.Hash(AuthCodePurpose.Activation, user.Id, code);
        current.Reissue(hash, clock.GetUtcNow(), ActivationCodePolicy.Validity);
        await EnqueueAsync(user, code, ct);
    }

    private Task EnqueueAsync(ApplicationUser user, string code, CancellationToken ct) =>
        outbox.EnqueueAsync(templates.ActivationCode(user.Email!, code, ActivationCodePolicy.ValidityMinutes), ct);
}
