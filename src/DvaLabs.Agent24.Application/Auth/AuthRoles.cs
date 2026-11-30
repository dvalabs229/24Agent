namespace DvaLabs.Agent24.Application.Auth;

/// <summary>Noms des rôles Identity (ADR-015). Le rôle Owner est créé par la migration A3.1.</summary>
public static class AuthRoles
{
    /// <summary>Propriétaire de l'entreprise : le créateur du compte.</summary>
    public const string Owner = "Owner";
}
