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
}
