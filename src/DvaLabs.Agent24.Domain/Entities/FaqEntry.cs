using DvaLabs.Agent24.Domain.Common;

namespace DvaLabs.Agent24.Domain.Entities;

/// <summary>
/// Une question fréquente et sa réponse. Elle ne contient jamais de prix ni de stock (ils sont lus en direct dans le
/// catalogue : une réponse recopiée serait fausse le jour où le prix change). L'ordre est celui choisi par l'entreprise.
/// </summary>
public sealed class FaqEntry : TenantEntity
{
    public const int QuestionMaxLength = 300;
    public const int AnswerMaxLength = 1000;
    /// <summary>Plafond par entreprise : l'agent lit la liste entière, donc elle doit rester raisonnable.</summary>
    public const int MaxPerTenant = 50;

    public string Question { get; private set; } = string.Empty;
    public string Answer { get; private set; } = string.Empty;
    public int SortOrder { get; private set; }

    // Les paramètres portent le nom exact des propriétés : c'est ce qui permet à EF Core de construire l'entité.
    public FaqEntry(Guid tenantId, string question, string answer, int sortOrder) : base(tenantId)
    {
        Apply(question, answer);
        SortOrder = sortOrder;
    }

    public void Update(string question, string answer) => Apply(question, answer);

    public void SetSortOrder(int sortOrder) => SortOrder = sortOrder;

    private void Apply(string question, string answer)
    {
        var cleanQuestion = TextRules.CleanRequired(question, QuestionMaxLength, "La question", "La question est obligatoire.");
        var cleanAnswer = TextRules.CleanRequired(answer, AnswerMaxLength, "La réponse", "La réponse est obligatoire.");

        Question = cleanQuestion;
        Answer = cleanAnswer;
    }
}
