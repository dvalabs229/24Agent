using DvaLabs.Agent24.Domain;
using DvaLabs.Agent24.Domain.Entities;

namespace DvaLabs.Agent24.Domain.Tests;

public class ConversationTests
{
    private static Conversation NewConversation() =>
        new(Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid());

    [Fact]
    public void New_conversation_lets_the_agent_reply()
    {
        Assert.True(NewConversation().CanAgentReply);
    }

    [Fact]
    public void TakeOver_silences_the_agent_and_clears_attention()
    {
        var c = NewConversation();
        c.RaiseAttention("Client mécontent");

        c.TakeOver();

        Assert.False(c.CanAgentReply);
        Assert.Equal(ConversationMode.Human, c.Mode);
        Assert.False(c.NeedsAttention);
        Assert.Null(c.AttentionReason);
    }

    [Fact]
    public void ResumeAgent_lets_the_agent_reply_again()
    {
        var c = NewConversation();
        c.TakeOver();

        c.ResumeAgent();

        Assert.True(c.CanAgentReply);
    }

    [Fact]
    public void Tenant_entities_require_a_tenant_id()
    {
        Assert.Throws<ArgumentException>(() => new Conversation(Guid.Empty, Guid.NewGuid(), Guid.NewGuid()));
    }
}
