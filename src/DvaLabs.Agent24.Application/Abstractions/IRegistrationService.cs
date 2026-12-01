namespace DvaLabs.Agent24.Application.Abstractions;

/// <param name="FullName">Nom complet de la personne qui crée le compte.</param>
/// <param name="CompanyName">Nom de l'entreprise : devient le nom du Tenant.</param>
/// <param name="TermsVersion">Version des CGU acceptées (preuve du consentement, y compris le risque WhatsApp/Wuzapi, ADR-015).</param>
public sealed record RegisterRequest(string FullName, string CompanyName, string Email, string Password, string TermsVersion)
{
    // Le mot de passe ne doit jamais finir dans un journal via ToString() ou une interpolation.
    public override string ToString() => nameof(RegisterRequest) + " { contenu masqué }";
}

public enum RegistrationStatus
{
    /// <summary>Compte créé, non activé ; un code a été mis en file d'envoi.</summary>
    Succeeded,

    /// <summary>L'adresse e-mail a déjà un compte. Dit clairement : l'inscription ne peut pas cacher les doublons.</summary>
    EmailAlreadyUsed,

    /// <summary>Champs ou mot de passe refusés ; <see cref="RegistrationResult.Errors"/> les liste en français.</summary>
    Invalid,

    /// <summary>Trop d'inscriptions récentes ; réessayer après <see cref="RegistrationResult.RetryAfter"/>.</summary>
    RateLimited,
}

public sealed record RegistrationResult(
    RegistrationStatus Status, Guid? UserId, IReadOnlyList<string> Errors, TimeSpan RetryAfter)
{
    public const string EmailAlreadyUsedMessage = "Cette adresse e-mail est déjà utilisée.";

    public bool Succeeded => Status == RegistrationStatus.Succeeded;

    public static RegistrationResult Success(Guid userId) =>
        new(RegistrationStatus.Succeeded, userId, [], TimeSpan.Zero);

    public static RegistrationResult DuplicateEmail() =>
        new(RegistrationStatus.EmailAlreadyUsed, null, [EmailAlreadyUsedMessage], TimeSpan.Zero);

    public static RegistrationResult Failure(params string[] errors) =>
        new(RegistrationStatus.Invalid, null, errors, TimeSpan.Zero);

    public static RegistrationResult TooManyAttempts(TimeSpan retryAfter) =>
        new(RegistrationStatus.RateLimited, null, [], retryAfter);
}

public interface IRegistrationService
{
    /// <summary>
    /// Crée, dans une seule transaction : le Tenant (nom de l'entreprise), l'utilisateur NON activé (consentement
    /// enregistré), son rôle Owner, le code d'activation (haché) et la mise en file de l'e-mail qui le contient.
    /// Tout ou rien. <paramref name="ipAddress"/> sert à la limitation des tentatives (inconnue : clé commune, la plus stricte).
    /// </summary>
    Task<RegistrationResult> RegisterAsync(RegisterRequest request, string? ipAddress = null, CancellationToken ct = default);
}
