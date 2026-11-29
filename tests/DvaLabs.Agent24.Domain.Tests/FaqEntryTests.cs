using DvaLabs.Agent24.Domain.Entities;

namespace DvaLabs.Agent24.Domain.Tests;

public sealed class FaqEntryTests
{
    private static readonly Guid Tenant = Guid.NewGuid();

    [Fact]
    public void New_entry_is_cleaned()
    {
        var entry = new FaqEntry(Tenant, "  Livrez-vous le dimanche ?  ", "  Non, du lundi au samedi.  ", 3);

        Assert.Equal("Livrez-vous le dimanche ?", entry.Question);
        Assert.Equal("Non, du lundi au samedi.", entry.Answer);
        Assert.Equal(3, entry.SortOrder);
        Assert.Equal(Tenant, entry.TenantId);
    }

    [Theory]
    [InlineData("", "Réponse")]
    [InlineData("   ", "Réponse")]
    [InlineData("Question", "")]
    [InlineData("Question", "   ")]
    public void Question_and_answer_are_required(string question, string answer)
    {
        Assert.Throws<ArgumentException>(() => new FaqEntry(Tenant, question, answer, 0));
    }

    [Fact]
    public void Too_long_texts_are_refused_with_the_limit_in_the_message()
    {
        Assert.Contains("300", Assert.Throws<ArgumentException>(() =>
            new FaqEntry(Tenant, new string('q', 301), "Réponse", 0)).Message);
        Assert.Contains("1000", Assert.Throws<ArgumentException>(() =>
            new FaqEntry(Tenant, "Question", new string('r', 1001), 0)).Message);

        var atTheLimit = new FaqEntry(Tenant, new string('q', 300), new string('r', 1000), 0);
        Assert.Equal(300, atTheLimit.Question.Length);
    }

    [Fact]
    public void A_failed_update_changes_nothing()
    {
        var entry = new FaqEntry(Tenant, "Question", "Réponse", 0);

        Assert.Throws<ArgumentException>(() => entry.Update("Nouvelle question", new string('r', 1001)));

        Assert.Equal("Question", entry.Question);
        Assert.Equal("Réponse", entry.Answer);
    }

    [Fact]
    public void Update_and_reorder()
    {
        var entry = new FaqEntry(Tenant, "Question", "Réponse", 0);

        entry.Update(" Autre question ", " Autre réponse ");
        entry.SetSortOrder(5);

        Assert.Equal("Autre question", entry.Question);
        Assert.Equal("Autre réponse", entry.Answer);
        Assert.Equal(5, entry.SortOrder);
    }
}
