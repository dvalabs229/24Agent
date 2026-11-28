using DvaLabs.Agent24.Domain.Common;

namespace DvaLabs.Agent24.Domain.Entities;

/// <summary>Un élément de la base de connaissance (FAQ, politique, description). Découpé et indexé plus tard.</summary>
public sealed class KnowledgeItem : TenantEntity
{
    public string Title { get; private set; }
    public string Content { get; private set; }
    public bool IsActive { get; private set; } = true;

    public KnowledgeItem(Guid tenantId, string title, string content) : base(tenantId)
    {
        if (string.IsNullOrWhiteSpace(title))
            throw new ArgumentException("Le titre est obligatoire.", nameof(title));
        if (string.IsNullOrWhiteSpace(content))
            throw new ArgumentException("Le contenu est obligatoire.", nameof(content));
        Title = title.Trim();
        Content = content.Trim();
    }

    public void Update(string title, string content)
    {
        if (string.IsNullOrWhiteSpace(title) || string.IsNullOrWhiteSpace(content))
            throw new ArgumentException("Titre et contenu sont obligatoires.");
        Title = title.Trim();
        Content = content.Trim();
    }

    public void Deactivate() => IsActive = false;
}
