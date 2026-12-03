using DvaLabs.Agent24.Domain.Common;

namespace DvaLabs.Agent24.Domain.Entities;

public sealed class Conversation : TenantEntity
{
    public Guid ChannelId { get; private set; }
    /// <summary>Identité du client sur ce canal : le fil est unique par identité.</summary>
    public Guid IdentityId { get; private set; }
    /// <summary>La personne derrière l'identité (dénormalisé pour éviter une jointure à chaque lecture).</summary>
    public Guid CustomerId { get; private set; }
    public ConversationMode Mode { get; private set; } = ConversationMode.Agent;
    public DateTimeOffset LastMessageAt { get; private set; } = DateTimeOffset.UtcNow;

    /// <summary>Motif pour lequel un humain est demandé ; null = rien à traiter.</summary>
    public AttentionKind? AttentionKind { get; private set; }
    public string? AttentionReason { get; private set; }
    /// <summary>Début de l'attente (première alerte non traitée) : sert à relancer le responsable après un délai.</summary>
    public DateTimeOffset? AttentionSince { get; private set; }

    /// <summary>Responsable qui a pris la main depuis la console ; null si la reprise vient du téléphone du propriétaire.</summary>
    public Guid? AssignedUserId { get; private set; }
    public DateTimeOffset? TakenOverAt { get; private set; }

    /// <summary>Dérivé du motif, jamais stocké à part : les deux ne peuvent pas se contredire.</summary>
    public bool NeedsAttention => AttentionKind is not null;

    /// <summary>Début du dernier message, pour la liste des conversations (évite de relire les messages).</summary>
    public string? LastMessagePreview { get; private set; }

    /// <summary>Messages du client pas encore vus par le responsable.</summary>
    public int UnreadCount { get; private set; }

    public const int PreviewMaxLength = 140;
    public const int AttentionReasonMaxLength = 500;

    public Conversation(Guid tenantId, Guid channelId, Guid identityId, Guid customerId) : base(tenantId)
    {
        if (channelId == Guid.Empty)
            throw new ArgumentException("Le canal est obligatoire.", nameof(channelId));
        if (identityId == Guid.Empty)
            throw new ArgumentException("L'identité est obligatoire.", nameof(identityId));
        if (customerId == Guid.Empty)
            throw new ArgumentException("Le client est obligatoire.", nameof(customerId));
        ChannelId = channelId;
        IdentityId = identityId;
        CustomerId = customerId;
    }

    /// <summary>L'agent ne répond que si la conversation est en mode Agent.</summary>
    public bool CanAgentReply => Mode == ConversationMode.Agent;

    /// <summary>
    /// Un humain prend la main : l'agent se tait et l'attention est levée. <paramref name="userId"/> est le responsable
    /// connecté, ou null quand la reprise vient du téléphone du propriétaire (l'assignation existante est alors conservée).
    /// La date de prise en main n'est fixée qu'au passage en mode Humain : les messages suivants ne la déplacent pas.
    /// </summary>
    public void TakeOver(Guid? userId = null, DateTimeOffset? at = null)
    {
        if (userId == Guid.Empty)
            throw new ArgumentException("Le responsable est invalide.", nameof(userId));

        if (Mode != ConversationMode.Human)
            TakenOverAt = (at ?? DateTimeOffset.UtcNow).ToUniversalTime();
        Mode = ConversationMode.Human;
        if (userId is { } id) AssignedUserId = id;
        ClearAttention();
    }

    public void Pause() => Mode = ConversationMode.Paused;

    /// <summary>L'agent reprend la main : la prise en main humaine (date, responsable) est terminée.</summary>
    public void ResumeAgent()
    {
        Mode = ConversationMode.Agent;
        TakenOverAt = null;
        AssignedUserId = null;
    }

    /// <summary>
    /// L'agent (ou une règle) demande l'intervention d'un humain, pour un motif typé. Une nouvelle alerte alors qu'une autre
    /// attend déjà met à jour le motif et la raison mais garde la date de début : le délai d'attente court depuis la première.
    /// Une raison trop longue est tronquée (elle vient souvent de l'agent : elle ne doit pas faire échouer son tour).
    /// </summary>
    public void RaiseAttention(AttentionKind kind, string reason, DateTimeOffset? at = null)
    {
        // Valeur persistée : une valeur hors énumération (cast, 0) rendrait la conversation inexplicable dans la console.
        if (!Enum.IsDefined(kind))
            throw new ArgumentOutOfRangeException(nameof(kind), kind, "Motif d'attention inconnu.");
        if (string.IsNullOrWhiteSpace(reason))
            throw new ArgumentException("La raison est obligatoire.", nameof(reason));

        var clean = reason.Trim();
        if (clean.Length > AttentionReasonMaxLength)
            clean = clean[..(AttentionReasonMaxLength - 1)] + "…";

        AttentionSince ??= (at ?? DateTimeOffset.UtcNow).ToUniversalTime();
        AttentionKind = kind;
        AttentionReason = clean;
    }

    public void ClearAttention()
    {
        AttentionKind = null;
        AttentionReason = null;
        AttentionSince = null;
    }

    public void Touch(DateTimeOffset at) => LastMessageAt = at;

    /// <summary>Un message du client arrive : aperçu, date et compteur de non lus.</summary>
    public void RegisterInbound(string text, DateTimeOffset at)
    {
        UpdateLastMessage(text, at);
        UnreadCount++;
    }

    /// <summary>Un message est envoyé au client (responsable ou agent) : il ne compte pas comme non lu.</summary>
    public void RegisterOutbound(string text, DateTimeOffset at) => UpdateLastMessage(text, at);

    public void MarkRead() => UnreadCount = 0;

    private void UpdateLastMessage(string text, DateTimeOffset at)
    {
        var utc = at.ToUniversalTime();
        // Un message plus ancien que le dernier connu (livraison tardive) ne remplace pas l'aperçu.
        if (LastMessagePreview is not null && utc < LastMessageAt) return;
        LastMessageAt = utc;
        LastMessagePreview = BuildPreview(text);
    }

    private static string BuildPreview(string? text)
    {
        var oneLine = string.Join(' ', (text ?? string.Empty).Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));
        return oneLine.Length <= PreviewMaxLength ? oneLine : oneLine[..(PreviewMaxLength - 1)] + "…";
    }
}
