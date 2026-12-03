using DvaLabs.Agent24.Domain;
using DvaLabs.Agent24.Domain.Entities;

namespace DvaLabs.Agent24.Domain.Tests;

public class ConversationTests
{
    private static readonly DateTimeOffset T0 = new(2026, 12, 3, 10, 0, 0, TimeSpan.Zero);

    private static Conversation NewConversation() =>
        new(Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid());

    [Fact]
    public void New_conversation_lets_the_agent_reply()
    {
        Assert.True(NewConversation().CanAgentReply);
    }

    [Fact]
    public void New_conversation_keeps_identity_and_customer_and_needs_no_attention()
    {
        var tenantId = Guid.NewGuid();
        var channelId = Guid.NewGuid();
        var identityId = Guid.NewGuid();
        var customerId = Guid.NewGuid();

        var c = new Conversation(tenantId, channelId, identityId, customerId);

        Assert.Equal(channelId, c.ChannelId);
        Assert.Equal(identityId, c.IdentityId);
        Assert.Equal(customerId, c.CustomerId);
        Assert.False(c.NeedsAttention);
        Assert.Null(c.AttentionKind);
        Assert.Null(c.AttentionSince);
        Assert.Null(c.AssignedUserId);
        Assert.Null(c.TakenOverAt);
    }

    [Fact]
    public void TakeOver_silences_the_agent_and_clears_attention()
    {
        var c = NewConversation();
        c.RaiseAttention(AttentionKind.Complaint, "Client mécontent", T0);

        c.TakeOver();

        Assert.False(c.CanAgentReply);
        Assert.Equal(ConversationMode.Human, c.Mode);
        Assert.False(c.NeedsAttention);
        Assert.Null(c.AttentionKind);
        Assert.Null(c.AttentionReason);
        Assert.Null(c.AttentionSince);
    }

    [Fact]
    public void TakeOver_records_the_user_and_the_date()
    {
        var c = NewConversation();
        var userId = Guid.NewGuid();

        c.TakeOver(userId, T0);

        Assert.Equal(userId, c.AssignedUserId);
        Assert.Equal(T0, c.TakenOverAt);
    }

    [Fact]
    public void TakeOver_without_a_user_keeps_the_existing_assignment()
    {
        var c = NewConversation();
        var userId = Guid.NewGuid();
        c.TakeOver(userId, T0);

        c.TakeOver(null, T0.AddMinutes(5));

        Assert.Equal(userId, c.AssignedUserId);
    }

    [Fact]
    public void TakeOver_keeps_the_first_date_while_the_conversation_stays_in_human_mode()
    {
        var c = NewConversation();
        c.TakeOver(Guid.NewGuid(), T0);

        c.TakeOver(Guid.NewGuid(), T0.AddMinutes(30));

        Assert.Equal(T0, c.TakenOverAt);
    }

    [Fact]
    public void TakeOver_after_a_pause_sets_the_date()
    {
        var c = NewConversation();
        c.Pause();

        c.TakeOver(null, T0);

        Assert.Equal(ConversationMode.Human, c.Mode);
        Assert.Equal(T0, c.TakenOverAt);
    }

    [Fact]
    public void TakeOver_rejects_an_empty_user_id_and_changes_nothing()
    {
        var c = NewConversation();

        Assert.Throws<ArgumentException>(() => c.TakeOver(Guid.Empty));

        Assert.Equal(ConversationMode.Agent, c.Mode);
        Assert.Null(c.TakenOverAt);
    }

    [Fact]
    public void ResumeAgent_lets_the_agent_reply_again_and_ends_the_human_takeover()
    {
        var c = NewConversation();
        c.TakeOver(Guid.NewGuid(), T0);

        c.ResumeAgent();

        Assert.True(c.CanAgentReply);
        Assert.Null(c.TakenOverAt);
        Assert.Null(c.AssignedUserId);
    }

    [Fact]
    public void RaiseAttention_records_kind_reason_and_start_date()
    {
        var c = NewConversation();

        c.RaiseAttention(AttentionKind.PaymentIssue, "  Paiement refusé deux fois  ", T0);

        Assert.True(c.NeedsAttention);
        Assert.Equal(AttentionKind.PaymentIssue, c.AttentionKind);
        Assert.Equal("Paiement refusé deux fois", c.AttentionReason);
        Assert.Equal(T0, c.AttentionSince);
    }

    [Theory]
    [InlineData(AttentionKind.HumanRequested)]
    [InlineData(AttentionKind.Complaint)]
    [InlineData(AttentionKind.OutOfPolicy)]
    [InlineData(AttentionKind.AgentUnsure)]
    [InlineData(AttentionKind.PaymentIssue)]
    [InlineData(AttentionKind.QuotaExceeded)]
    [InlineData(AttentionKind.Other)]
    public void RaiseAttention_accepts_every_kind(AttentionKind kind)
    {
        var c = NewConversation();

        c.RaiseAttention(kind, "Raison", T0);

        Assert.Equal(kind, c.AttentionKind);
    }

    [Fact]
    public void RaiseAttention_again_updates_kind_and_reason_but_keeps_the_first_start_date()
    {
        var c = NewConversation();
        c.RaiseAttention(AttentionKind.AgentUnsure, "Question hors catalogue", T0);

        c.RaiseAttention(AttentionKind.Complaint, "Le client s'énerve", T0.AddMinutes(8));

        Assert.Equal(AttentionKind.Complaint, c.AttentionKind);
        Assert.Equal("Le client s'énerve", c.AttentionReason);
        Assert.Equal(T0, c.AttentionSince);
    }

    [Fact]
    public void RaiseAttention_after_a_takeover_starts_a_new_wait()
    {
        var c = NewConversation();
        c.RaiseAttention(AttentionKind.Complaint, "Premier", T0);
        c.TakeOver();

        c.RaiseAttention(AttentionKind.HumanRequested, "Second", T0.AddHours(2));

        Assert.Equal(T0.AddHours(2), c.AttentionSince);
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    public void RaiseAttention_requires_a_reason(string reason)
    {
        var c = NewConversation();

        Assert.Throws<ArgumentException>(() => c.RaiseAttention(AttentionKind.Other, reason));

        Assert.False(c.NeedsAttention);
    }

    [Fact]
    public void RaiseAttention_requires_a_defined_kind()
    {
        var c = NewConversation();

        Assert.Throws<ArgumentOutOfRangeException>(() => c.RaiseAttention((AttentionKind)0, "Raison"));
        Assert.Throws<ArgumentOutOfRangeException>(() => c.RaiseAttention((AttentionKind)99, "Raison"));

        Assert.False(c.NeedsAttention);
        Assert.Null(c.AttentionSince);
    }

    [Fact]
    public void RaiseAttention_truncates_a_reason_that_is_too_long()
    {
        var c = NewConversation();

        c.RaiseAttention(AttentionKind.AgentUnsure, new string('x', Conversation.AttentionReasonMaxLength + 100), T0);

        Assert.Equal(Conversation.AttentionReasonMaxLength, c.AttentionReason!.Length);
        Assert.EndsWith("…", c.AttentionReason);
    }

    [Fact]
    public void ClearAttention_resets_kind_reason_and_start_date()
    {
        var c = NewConversation();
        c.RaiseAttention(AttentionKind.Complaint, "Raison", T0);

        c.ClearAttention();

        Assert.False(c.NeedsAttention);
        Assert.Null(c.AttentionKind);
        Assert.Null(c.AttentionReason);
        Assert.Null(c.AttentionSince);
    }

    [Fact]
    public void Tenant_entities_require_a_tenant_id()
    {
        Assert.Throws<ArgumentException>(() => new Conversation(Guid.Empty, Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid()));
    }

    [Fact]
    public void Channel_identity_and_customer_are_required()
    {
        Assert.Throws<ArgumentException>(() => new Conversation(Guid.NewGuid(), Guid.Empty, Guid.NewGuid(), Guid.NewGuid()));
        Assert.Throws<ArgumentException>(() => new Conversation(Guid.NewGuid(), Guid.NewGuid(), Guid.Empty, Guid.NewGuid()));
        Assert.Throws<ArgumentException>(() => new Conversation(Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(), Guid.Empty));
    }
}
