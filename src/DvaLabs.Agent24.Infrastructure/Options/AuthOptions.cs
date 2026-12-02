using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Options;

namespace DvaLabs.Agent24.Infrastructure.Options;

/// <summary>
/// Section « Auth » : secret du code d'activation, purge des comptes jamais activés et adresse publique de l'application (ADR-015).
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

    /// <summary>
    /// Adresse publique de l'application (ex. https://app.exemple.com), racine des liens envoyés par e-mail (réinitialisation).
    /// Fixée par la configuration, jamais déduite de la requête : un en-tête Host falsifié ne doit pas pouvoir rediriger le lien.
    /// Obligatoire hors Development, en https.
    /// </summary>
    public string PublicBaseUrl { get; set; } = string.Empty;

    /// <summary>
    /// Analyse <see cref="PublicBaseUrl"/> : URL absolue http(s) (https seulement si <paramref name="requireHttps"/>), sans
    /// identifiants, paramètres ni ancre. Un chemin est permis (application servie sous un préfixe).
    /// </summary>
    public static bool TryParsePublicBaseUrl(string? value, bool requireHttps, out Uri baseUrl)
    {
        baseUrl = null!;
        var text = value?.Trim();
        if (string.IsNullOrEmpty(text) || text.Any(c => char.IsWhiteSpace(c) || char.IsControl(c) || c is '"' or '<' or '>'))
            return false;
        if (!Uri.TryCreate(text, UriKind.Absolute, out var uri))
            return false;

        var schemeOk = requireHttps
            ? uri.Scheme == Uri.UriSchemeHttps
            : uri.Scheme == Uri.UriSchemeHttps || uri.Scheme == Uri.UriSchemeHttp;
        if (!schemeOk || uri.UserInfo.Length > 0 || uri.Query.Length > 0 || uri.Fragment.Length > 0)
            return false;

        baseUrl = uri;
        return true;
    }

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

        // Hors Development : obligatoire et en https (le cookie de connexion l'est aussi). En Development : facultatif ici
        // (appsettings.Development.json le fournit), http accepté ; une valeur présente doit rester valide.
        var isDevelopment = environment.IsDevelopment();
        if (string.IsNullOrWhiteSpace(options.PublicBaseUrl))
        {
            if (!isDevelopment)
                errors.Add("Auth:PublicBaseUrl est obligatoire hors Development (adresse https de l'application, utilisée dans les liens des e-mails).");
        }
        else if (!AuthOptions.TryParsePublicBaseUrl(options.PublicBaseUrl, requireHttps: !isDevelopment, out _))
        {
            errors.Add(isDevelopment
                ? "Auth:PublicBaseUrl doit être une URL absolue http(s), sans identifiants, paramètres ni ancre."
                : "Auth:PublicBaseUrl doit être une URL absolue https, sans identifiants, paramètres ni ancre.");
        }

        if (options.UnactivatedAccountRetentionDays is < 1 or > 365)
            errors.Add("Auth:UnactivatedAccountRetentionDays doit être compris entre 1 et 365.");

        return errors.Count == 0 ? ValidateOptionsResult.Success : ValidateOptionsResult.Fail(errors);
    }
}
