namespace DvaLabs.Agent24.Application.Abstractions;

/// <summary>Ce que le worker transmet à un gestionnaire. Le tenant courant (ITenantContext) est déjà fixé dans le scope.</summary>
/// <param name="Attempt">Numéro de la tentative en cours (1 = première).</param>
public sealed record JobContext(Guid JobId, string Type, Guid? TenantId, string Payload, int Attempt, string? SerializationKey);

/// <summary>
/// Traite un type de tâche. Enregistré en scoped (<c>AddScoped&lt;IJobHandler, MonGestionnaire&gt;</c>) : le worker
/// ouvre un scope par tâche. Lever une exception = échec (nouvel essai, puis abandon). Ne rien mettre de sensible dans le message.
/// </summary>
public interface IJobHandler
{
    /// <summary>Type de tâche pris en charge (comparaison exacte). Un seul gestionnaire par type.</summary>
    string Type { get; }

    Task HandleAsync(JobContext context, CancellationToken ct);
}
