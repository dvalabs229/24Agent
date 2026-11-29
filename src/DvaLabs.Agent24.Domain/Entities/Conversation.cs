using DvaLabs.Agent24.Domain.Common;

namespace DvaLabs.Agent24.Domain.Entities;

public sealed class Conversation : TenantEntity
{
    public Guid ChannelId { get; private set; }
    public Guid ContactId { get; private set; }
    public ConversationMode Mode { get; private set; } = ConversationMode.Agent;
    public DateTimeOffset LastMessageAt { get; private set; } = DateTimeOffset.UtcNow;
    public bool NeedsAttention { get; private set; }
    public string? AttentionReason { get; private set; }

    /// <summary>Début du dernier message, pour la liste des conversations (évite de relire les messages).</summary>
    public string? LastMessagePreview { get; private set; }

    /// <summary>Messages du client pas encore vus par le responsable.</summary>
    public int UnreadCount { get; private set; }

    public const int PreviewMaxLength = 140;

    public Conversation(Guid tenantId, Guid channelId, Guid contactId) : base(tenantId)
    {
        ChannelId = channelId;
        ContactId = contactId;
    }

    /// <summary>L'agent ne répond que si la conversation est en mode Agent.</summary>
    public bool CanAgentReply => Mode == ConversationMode.Agent;

    /// <summary>Le responsable prend la main : l'agent se tait.</summary>
    public void TakeOver()
    {
        Mode = ConversationMode.Human;
        ClearAttention();
    }

    public void Pause() => Mode = ConversationMode.Paused;

    public void ResumeAgent() => Mode = ConversationMode.Agent;

    /// <summary>L'agent (ou une règle) demande l'intervention d'un humain.</summary>
    public void RaiseAttention(string reason)
    {
        if (string.IsNullOrWhiteSpace(reason))
            throw new ArgumentException("La raison est obligatoire.", nameof(reason));
        NeedsAttention = true;
        AttentionReason = reason.Trim();
    }

    public void ClearAttention()
    {
        NeedsAttention = false;
        AttentionReason = null;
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
