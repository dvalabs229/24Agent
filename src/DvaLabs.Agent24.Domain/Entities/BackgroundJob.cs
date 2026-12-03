using DvaLabs.Agent24.Domain.Common;

namespace DvaLabs.Agent24.Domain.Entities;

/// <summary>
/// Tâche durable de la file unique (ADR-020). Volontairement NON tenant-scopée (pas de TenantEntity, donc pas de
/// filtre de requête) : le worker la lit avant de fixer le tenant. TenantId est une simple information, nullable
/// (tâches techniques sans tenant). Les transitions d'état sont faites par le worker en SQL conditionnel
/// (prise, succès, échec), pour rester correctes quand plusieurs instances se disputent la même ligne.
/// </summary>
public sealed class BackgroundJob : Entity
{
    public const int TypeMaxLength = 100;
    public const int KeyMaxLength = 200;
    /// <summary>Le type d'exception suffit : jamais de message ni de contenu (ADR-020).</summary>
    public const int LastErrorMaxLength = 200;

    /// <summary>Sélectionne le gestionnaire (ex. « agent.reply »).</summary>
    public string Type { get; private set; }
    public Guid? TenantId { get; private set; }
    /// <summary>Charge utile (JSON). Vidée une fois la tâche réussie : elle peut contenir des messages clients.</summary>
    public string Payload { get; private set; }
    public BackgroundJobStatus Status { get; private set; } = BackgroundJobStatus.Pending;
    /// <summary>Échéance de la prochaine tentative (UTC).</summary>
    public DateTimeOffset RunAt { get; private set; }
    /// <summary>Nombre de tentatives DÉMARRÉES (compté à la prise) : une tâche qui plante le process est donc bornée aussi.</summary>
    public int Attempts { get; private set; }
    /// <summary>Fin du verrou de la tâche en cours ; passé ce délai, un autre worker peut la reprendre.</summary>
    public DateTimeOffset? LockedUntil { get; private set; }
    /// <summary>Deux tâches de même clé ne s'exécutent jamais en parallèle (ex. une conversation).</summary>
    public string? SerializationKey { get; private set; }
    /// <summary>Unique quand renseignée : une seconde mise en file avec la même clé n'ajoute rien.</summary>
    public string? DedupKey { get; private set; }
    /// <summary>Type de la dernière exception uniquement.</summary>
    public string? LastError { get; private set; }
    /// <summary>Écart au schéma docs/08 : date de fin (succès ou abandon), nécessaire à la purge des tâches anciennes.</summary>
    public DateTimeOffset? FinishedAt { get; private set; }

    public BackgroundJob(string type, string payload, Guid? tenantId, DateTimeOffset runAt,
        string? serializationKey, string? dedupKey)
    {
        if (string.IsNullOrWhiteSpace(type))
            throw new ArgumentException("Le type de tâche est obligatoire.", nameof(type));
        if (type.Length > TypeMaxLength)
            throw new ArgumentException($"Le type de tâche dépasse {TypeMaxLength} caractères.", nameof(type));
        if (tenantId == Guid.Empty)
            throw new ArgumentException("TenantId ne peut pas être vide (utiliser null pour aucune).", nameof(tenantId));
        if (serializationKey is not null && (string.IsNullOrWhiteSpace(serializationKey) || serializationKey.Length > KeyMaxLength))
            throw new ArgumentException($"La clé de sérialisation est vide ou dépasse {KeyMaxLength} caractères.", nameof(serializationKey));
        if (dedupKey is not null && (string.IsNullOrWhiteSpace(dedupKey) || dedupKey.Length > KeyMaxLength))
            throw new ArgumentException($"La clé de déduplication est vide ou dépasse {KeyMaxLength} caractères.", nameof(dedupKey));

        Type = type;
        Payload = string.IsNullOrWhiteSpace(payload) ? "{}" : payload;
        TenantId = tenantId;
        // Npgsql n'accepte que des DateTimeOffset en UTC pour timestamptz.
        RunAt = runAt.ToUniversalTime();
        SerializationKey = serializationKey;
        DedupKey = dedupKey;
    }
}
