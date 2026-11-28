using DvaLabs.Agent24.Domain.Common;

namespace DvaLabs.Agent24.Domain.Entities;

public sealed class Tenant : Entity
{
    public string Name { get; private set; }
    public bool IsActive { get; private set; } = true;

    public Tenant(string name)
    {
        if (string.IsNullOrWhiteSpace(name))
            throw new ArgumentException("Le nom est obligatoire.", nameof(name));
        Name = name.Trim();
    }
}
