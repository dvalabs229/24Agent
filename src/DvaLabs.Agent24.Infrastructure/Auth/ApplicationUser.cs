using Microsoft.AspNetCore.Identity;

namespace DvaLabs.Agent24.Infrastructure.Auth;

public sealed class ApplicationUser : IdentityUser<Guid>
{
    public const int FullNameMaxLength = 200;
    public const int TermsVersionMaxLength = 32;

    public Guid TenantId { get; set; }

    /// <summary>Nom complet saisi à l'inscription. Nul pour les comptes créés avant la refonte.</summary>
    public string? FullName { get; set; }

    /// <summary>Moment où l'utilisateur a accepté les CGU. Nul pour les comptes antérieurs au consentement.</summary>
    public DateTimeOffset? TermsAcceptedAt { get; set; }

    /// <summary>Version des CGU acceptées (preuve du consentement, y compris le risque WhatsApp/Wuzapi, ADR-015).</summary>
    public string? TermsVersion { get; set; }

    public DateTimeOffset CreatedAt { get; set; } = DateTimeOffset.UtcNow;
}
