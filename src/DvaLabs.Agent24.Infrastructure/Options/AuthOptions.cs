using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Options;

namespace DvaLabs.Agent24.Infrastructure.Options;

/// <summary>
/// Section « Auth » : secret du code d'activation et purge des comptes jamais activés (ADR-015).
/// Le secret vient des secrets de déploiement (Auth__CodePepper), jamais du dépôt.
/// </summary>
public sealed class AuthOptions
{
    public const string SectionName = "Auth";
    public const int CodePepperMinLength = 32;
    public const int DefaultUnactivatedRetentionDays = 7;

    /// <summary>
    /// Secret serveur (« poivre ») du HMAC des codes : 32 caractères minimum. Sans lui, un code à 6 chiffres haché
    /// se retrouverait en un million d'essais si la base fuyait. Changer le secret invalide les codes en cours.
    /// </summary>
    public string CodePepper { get; set; } = string.Empty;

    /// <summary>Âge (en jours) au-delà duquel un compte jamais activé est supprimé, avec son entreprise. Défaut : 7.</summary>
    public int UnactivatedAccountRetentionDays { get; set; } = DefaultUnactivatedRetentionDays;

    public bool HasValidPepper => !string.IsNullOrWhiteSpace(CodePepper) && CodePepper.Length >= CodePepperMinLength;
}

/// <summary>
/// Contrôle la section « Auth » au démarrage (ValidateOnStart) : hors Development, un secret manquant ou trop court
/// empêche l'application de démarrer. En Development, le secret de appsettings.Development.json suffit ; s'il manque,
/// <c>CodeHasher</c> refusera de s'initialiser à la première utilisation. Les messages nomment les clés, jamais de valeur.
/// </summary>
public sealed class AuthOptionsValidator(IHostEnvironment environment) : IValidateOptions<AuthOptions>
{
    public ValidateOptionsResult Validate(string? name, AuthOptions options)
    {
        var errors = new List<string>();

        if (!environment.IsDevelopment() && !options.HasValidPepper)
            errors.Add($"Auth:CodePepper est obligatoire hors Development et doit contenir au moins {AuthOptions.CodePepperMinLength} caractères.");

        if (options.UnactivatedAccountRetentionDays is < 1 or > 365)
            errors.Add("Auth:UnactivatedAccountRetentionDays doit être compris entre 1 et 365.");

        return errors.Count == 0 ? ValidateOptionsResult.Success : ValidateOptionsResult.Fail(errors);
    }
}
