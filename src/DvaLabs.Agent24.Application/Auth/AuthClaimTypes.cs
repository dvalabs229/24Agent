namespace DvaLabs.Agent24.Application.Auth;

/// <summary>Types de claims propres à l'utilisateur, à côté de <c>TenantClaimTypes</c>.</summary>
public static class AuthClaimTypes
{
    /// <summary>Nom complet saisi à l'inscription (ClaimTypes.Name porte déjà l'adresse e-mail).</summary>
    public const string FullName = "full_name";
}
