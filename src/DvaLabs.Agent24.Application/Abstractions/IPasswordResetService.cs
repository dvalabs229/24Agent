namespace DvaLabs.Agent24.Application.Abstractions;

public enum PasswordResetRequestStatus
{
    /// <summary>
    /// Demande prise en compte. Réponse NEUTRE : identique que l'adresse ait un compte activé ou non (un lien n'est
    /// envoyé que dans le premier cas). L'écran ne doit rien dire de plus que « si un compte existe, un e-mail part ».
    /// </summary>
    Accepted,

    /// <summary>L'adresse n'est pas une adresse e-mail valide (aucun rapport avec l'existence d'un compte).</summary>
    InvalidEmail,

    /// <summary>Une demande vient d'être faite pour cette adresse : attendre <see cref="PasswordResetRequestResult.RetryAfter"/>. Suivi par adresse, jamais par compte.</summary>
    TooSoon,

    /// <summary>Trop de demandes récentes (par IP ou par adresse) ; réessayer après <see cref="PasswordResetRequestResult.RetryAfter"/>.</summary>
    RateLimited,
}

public sealed record PasswordResetRequestResult(PasswordResetRequestStatus Status, TimeSpan RetryAfter = default)
{
    public static PasswordResetRequestResult Neutral() => new(PasswordResetRequestStatus.Accepted);
    public static PasswordResetRequestResult Malformed() => new(PasswordResetRequestStatus.InvalidEmail);
    public static PasswordResetRequestResult WaitBeforeRetrying(TimeSpan retryAfter) => new(PasswordResetRequestStatus.TooSoon, retryAfter);
    public static PasswordResetRequestResult TooManyAttempts(TimeSpan retryAfter) => new(PasswordResetRequestStatus.RateLimited, retryAfter);
}

public enum PasswordResetStatus
{
    /// <summary>Mot de passe changé, sessions invalidées, e-mail de notification mis en file.</summary>
    Succeeded,

    /// <summary>Lien invalide, expiré ou déjà utilisé (même réponse dans les trois cas : aucun oracle).</summary>
    InvalidToken,

    /// <summary>Le nouveau mot de passe ne respecte pas la politique ; <see cref="PasswordResetResult.Errors"/> liste les règles en français. Le lien reste utilisable.</summary>
    PasswordRejected,
}

public sealed record PasswordResetResult(PasswordResetStatus Status, IReadOnlyList<string> Errors)
{
    public bool Succeeded => Status == PasswordResetStatus.Succeeded;

    public static PasswordResetResult Success() => new(PasswordResetStatus.Succeeded, []);
    public static PasswordResetResult BadToken() => new(PasswordResetStatus.InvalidToken, []);
    public static PasswordResetResult Rejected(IReadOnlyList<string> errors) => new(PasswordResetStatus.PasswordRejected, errors);
}

/// <summary>
/// Réinitialisation du mot de passe par lien envoyé par e-mail (ADR-015). Règles : voir <c>PasswordResetPolicy</c>.
/// Le lien porte l'identifiant du compte et un jeton Identity d'un fournisseur dédié, lié au SecurityStamp : il ne sert
/// qu'une fois (le changement de mot de passe renouvelle le SecurityStamp) et expire après 30 minutes.
/// </summary>
public interface IPasswordResetService
{
    /// <summary>
    /// Envoie le lien si l'adresse a un compte activé ; sinon n'envoie rien. La réponse ne dépend jamais de l'existence du compte.
    /// Le délai entre deux demandes et la limitation (<c>AuthAction.ForgotPassword</c>) suivent l'adresse normalisée,
    /// <paramref name="ipAddress"/> sert à la limitation (inconnue : clé commune, la plus stricte).
    /// </summary>
    Task<PasswordResetRequestResult> RequestAsync(string email, string? ipAddress = null, CancellationToken ct = default);

    /// <summary>Le lien est-il encore utilisable ? Ne consomme pas le jeton (affichage immédiat de « Lien expiré » à l'ouverture de la page).</summary>
    Task<bool> ValidateTokenAsync(Guid userId, string token, CancellationToken ct = default);

    /// <summary>
    /// Comme <see cref="ValidateTokenAsync"/>, mais renvoie l'adresse du compte quand le lien est utilisable (null sinon : lien invalide,
    /// expiré, déjà utilisé, compte inconnu ou non activé, sans distinction). Sert à l'écran « Nouveau mot de passe » (« … pour awa@… »).
    /// L'adresse n'est donnée qu'à celui qui détient un jeton valide : aucune information sur un compte sans le lien.
    /// </summary>
    Task<string?> FindEmailForTokenAsync(Guid userId, string token, CancellationToken ct = default);

    /// <summary>
    /// Change le mot de passe si le jeton est valide et le mot de passe conforme (<c>PasswordRules</c>). Le jeton n'est consommé
    /// qu'en cas de succès. Les sessions existantes sont invalidées et un e-mail « mot de passe modifié » est mis en file.
    /// </summary>
    Task<PasswordResetResult> ResetAsync(Guid userId, string token, string newPassword, CancellationToken ct = default);
}
