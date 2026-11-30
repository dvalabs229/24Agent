using DvaLabs.Agent24.Application.Abstractions;

namespace DvaLabs.Agent24.Infrastructure.Options;

/// <summary>Seuils d'une action d'authentification sur une fenêtre glissante.</summary>
public sealed class AuthLimitPolicy
{
    /// <summary>Tentatives acceptées par adresse IP (IPv6 : par préfixe /64) dans la fenêtre.</summary>
    public int MaxPerIp { get; set; }

    /// <summary>Tentatives acceptées par adresse e-mail (normalisée) dans la fenêtre, quelle que soit l'IP.</summary>
    public int MaxPerEmail { get; set; }

    public int WindowSeconds { get; set; }

    internal void Validate(string name, List<string> errors)
    {
        if (MaxPerIp is < 1 or > 100_000)
            errors.Add($"AuthLimits:{name}:MaxPerIp doit être compris entre 1 et 100000.");
        if (MaxPerEmail is < 1 or > 100_000)
            errors.Add($"AuthLimits:{name}:MaxPerEmail doit être compris entre 1 et 100000.");
        if (WindowSeconds is < 1 or > 86_400)
            errors.Add($"AuthLimits:{name}:WindowSeconds doit être compris entre 1 et 86400.");
    }
}

/// <summary>Plafond du middleware RateLimiter : requêtes par IP, toutes routes d'authentification confondues.</summary>
public sealed class AuthRouteLimit
{
    public int PermitLimit { get; set; } = 30;
    public int WindowSeconds { get; set; } = 60;
}

/// <summary>
/// Section « AuthLimits » : politiques de <see cref="IAuthAttemptLimiter"/> (par action) et plafond HTTP par IP
/// sur les routes d'authentification. Les valeurs par défaut conviennent à un usage normal ; les ajuster par configuration.
/// </summary>
public sealed class AuthLimitsOptions
{
    public const string SectionName = "AuthLimits";

    public AuthLimitPolicy Login { get; set; } = new() { MaxPerIp = 20, MaxPerEmail = 10, WindowSeconds = 900 };
    public AuthLimitPolicy Register { get; set; } = new() { MaxPerIp = 5, MaxPerEmail = 3, WindowSeconds = 3600 };
    public AuthLimitPolicy Activate { get; set; } = new() { MaxPerIp = 20, MaxPerEmail = 10, WindowSeconds = 900 };
    public AuthLimitPolicy ResendCode { get; set; } = new() { MaxPerIp = 10, MaxPerEmail = 5, WindowSeconds = 3600 };
    public AuthLimitPolicy ForgotPassword { get; set; } = new() { MaxPerIp = 10, MaxPerEmail = 3, WindowSeconds = 3600 };

    /// <summary>Plafond par IP du middleware RateLimiter (réponse 429).</summary>
    public AuthRouteLimit Routes { get; set; } = new();

    public AuthLimitPolicy For(AuthAction action) => action switch
    {
        AuthAction.Login => Login,
        AuthAction.Register => Register,
        AuthAction.Activate => Activate,
        AuthAction.ResendCode => ResendCode,
        AuthAction.ForgotPassword => ForgotPassword,
        _ => throw new ArgumentOutOfRangeException(nameof(action), action, "Action d'authentification inconnue."),
    };

    /// <summary>Liste les problèmes de configuration (vide si tout va bien). Les messages nomment les clés, jamais de valeur sensible.</summary>
    public IReadOnlyList<string> Validate()
    {
        var errors = new List<string>();
        Login.Validate(nameof(Login), errors);
        Register.Validate(nameof(Register), errors);
        Activate.Validate(nameof(Activate), errors);
        ResendCode.Validate(nameof(ResendCode), errors);
        ForgotPassword.Validate(nameof(ForgotPassword), errors);

        if (Routes.PermitLimit is < 1 or > 100_000)
            errors.Add("AuthLimits:Routes:PermitLimit doit être compris entre 1 et 100000.");
        if (Routes.WindowSeconds is < 1 or > 86_400)
            errors.Add("AuthLimits:Routes:WindowSeconds doit être compris entre 1 et 86400.");
        return errors;
    }
}
