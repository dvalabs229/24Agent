namespace DvaLabs.Agent24.Application.Abstractions;

public enum VerifyStatus
{
    /// <summary>Code exact : le compte est activé.</summary>
    Succeeded,

    /// <summary>Code faux ; <see cref="VerifyActivationResult.AttemptsRemaining"/> dit combien d'essais restent.</summary>
    InvalidCode,

    /// <summary>Code périmé (ou jamais émis) : en demander un nouveau.</summary>
    Expired,

    /// <summary>Essais épuisés : le code est invalidé, même le bon ne marche plus. Demander un nouveau code.</summary>
    Blocked,

    /// <summary>Aucun compte en attente d'activation pour cette adresse (inconnue ou déjà activée : même réponse, pas d'oracle).</summary>
    NoPendingAccount,

    /// <summary>Trop de tentatives récentes ; réessayer après <see cref="VerifyActivationResult.RetryAfter"/>.</summary>
    RateLimited,
}

public sealed record VerifyActivationResult(
    VerifyStatus Status, Guid? UserId = null, int? AttemptsRemaining = null, TimeSpan RetryAfter = default)
{
    public bool Succeeded => Status == VerifyStatus.Succeeded;

    public static VerifyActivationResult Activated(Guid userId) => new(VerifyStatus.Succeeded, UserId: userId);
    public static VerifyActivationResult Invalid(int attemptsRemaining) => new(VerifyStatus.InvalidCode, AttemptsRemaining: attemptsRemaining);
    public static VerifyActivationResult CodeExpired() => new(VerifyStatus.Expired);
    public static VerifyActivationResult TooManyWrongCodes() => new(VerifyStatus.Blocked);
    public static VerifyActivationResult NothingToActivate() => new(VerifyStatus.NoPendingAccount);
    public static VerifyActivationResult TooManyAttempts(TimeSpan retryAfter) => new(VerifyStatus.RateLimited, RetryAfter: retryAfter);
}

public enum ResendStatus
{
    /// <summary>Nouveau code mis en file d'envoi ; l'ancien ne vaut plus rien.</summary>
    Sent,

    /// <summary>Un code vient d'être envoyé : attendre <see cref="ResendCodeResult.RetryAfter"/>.</summary>
    TooSoon,

    /// <summary>Aucun compte en attente d'activation pour cette adresse (inconnue ou déjà activée).</summary>
    NoPendingAccount,

    /// <summary>Trop de demandes récentes ; réessayer après <see cref="ResendCodeResult.RetryAfter"/>.</summary>
    RateLimited,
}

public sealed record ResendCodeResult(ResendStatus Status, TimeSpan RetryAfter = default)
{
    public static ResendCodeResult CodeSent() => new(ResendStatus.Sent);
    public static ResendCodeResult WaitBeforeResending(TimeSpan retryAfter) => new(ResendStatus.TooSoon, retryAfter);
    public static ResendCodeResult NothingToSend() => new(ResendStatus.NoPendingAccount);
    public static ResendCodeResult TooManyAttempts(TimeSpan retryAfter) => new(ResendStatus.RateLimited, retryAfter);
}

public enum ChangeEmailStatus
{
    /// <summary>Adresse changée ; un nouveau code part vers la nouvelle adresse (l'ancien code est invalidé).</summary>
    Changed,

    /// <summary>La nouvelle adresse n'est pas une adresse e-mail valide.</summary>
    InvalidEmail,

    /// <summary>La nouvelle adresse est identique à l'actuelle : rien n'a changé ni n'a été envoyé.</summary>
    SameEmail,

    /// <summary>La nouvelle adresse appartient déjà à un autre compte.</summary>
    EmailAlreadyUsed,

    /// <summary>Aucun compte en attente d'activation pour l'adresse actuelle (inconnue ou déjà activée).</summary>
    NoPendingAccount,

    /// <summary>Trop de demandes récentes ; réessayer après <see cref="ChangeEmailResult.RetryAfter"/>.</summary>
    RateLimited,
}

/// <param name="NewEmail">Adresse enregistrée (nettoyée), renseignée seulement si <see cref="ChangeEmailStatus.Changed"/>.</param>
public sealed record ChangeEmailResult(ChangeEmailStatus Status, string? NewEmail = null, TimeSpan RetryAfter = default)
{
    public static ChangeEmailResult EmailChanged(string newEmail) => new(ChangeEmailStatus.Changed, NewEmail: newEmail);
    public static ChangeEmailResult Rejected(ChangeEmailStatus status) => new(status);
    public static ChangeEmailResult TooManyAttempts(TimeSpan retryAfter) => new(ChangeEmailStatus.RateLimited, RetryAfter: retryAfter);
}

/// <summary>
/// Activation d'un compte par code à 6 chiffres envoyé par e-mail (ADR-015). Règles : voir <c>ActivationCodePolicy</c>.
/// Les appels sont identifiés par l'adresse e-mail du compte en attente : l'appelant (écran) doit la tenir d'un parcours
/// d'inscription ou de connexion en cours (cookie protégé de courte durée), jamais d'un paramètre d'URL libre.
/// <paramref name="ipAddress"/> sert à la limitation des tentatives ; inconnue, une clé commune (la plus stricte) s'applique.
/// </summary>
public interface IAccountActivationService
{
    /// <summary>Vérifie le code. Chaque essai bien formé est compté AVANT la comparaison ; 5 essais, puis invalidation. Usage unique.</summary>
    Task<VerifyActivationResult> VerifyAsync(string email, string code, string? ipAddress = null, CancellationToken ct = default);

    /// <summary>Envoie un nouveau code (le précédent est invalidé), au plus un toutes les 60 secondes.</summary>
    Task<ResendCodeResult> ResendAsync(string email, string? ipAddress = null, CancellationToken ct = default);

    /// <summary>
    /// Change l'adresse d'un compte NON activé (faute de frappe à l'inscription), vérifie qu'elle est libre et envoie
    /// un nouveau code à la nouvelle adresse. Pas de délai de 60 s ici : corriger une faute ne doit pas faire attendre.
    /// </summary>
    Task<ChangeEmailResult> ChangeEmailAsync(string currentEmail, string newEmail, string? ipAddress = null, CancellationToken ct = default);
}
