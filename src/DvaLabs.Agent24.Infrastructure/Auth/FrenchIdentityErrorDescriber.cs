using DvaLabs.Agent24.Application.Auth;
using Microsoft.AspNetCore.Identity;

namespace DvaLabs.Agent24.Infrastructure.Auth;

/// <summary>
/// Messages d'erreur d'Identity en français. Les codes restent ceux d'Identity (nom de la méthode) : seul le texte change.
/// Les messages n'incluent ni adresse e-mail ni nom d'utilisateur saisis : une erreur ne doit jamais faire écho à une
/// donnée personnelle (journaux, captures d'écran). Les règles de mot de passe viennent de <see cref="PasswordRules"/>.
/// </summary>
public sealed class FrenchIdentityErrorDescriber : IdentityErrorDescriber
{
    private static IdentityError Error(string code, string description) => new() { Code = code, Description = description };

    public override IdentityError DefaultError() =>
        Error(nameof(DefaultError), "Une erreur inattendue s'est produite. Veuillez réessayer.");

    public override IdentityError ConcurrencyFailure() =>
        Error(nameof(ConcurrencyFailure), "Les données ont été modifiées entre-temps. Veuillez réessayer.");

    public override IdentityError PasswordMismatch() =>
        Error(nameof(PasswordMismatch), "Mot de passe incorrect.");

    public override IdentityError InvalidToken() =>
        Error(nameof(InvalidToken), "Ce lien ou ce code n'est pas valide ou a expiré.");

    public override IdentityError RecoveryCodeRedemptionFailed() =>
        Error(nameof(RecoveryCodeRedemptionFailed), "Le code de récupération n'est pas valide.");

    public override IdentityError LoginAlreadyAssociated() =>
        Error(nameof(LoginAlreadyAssociated), "Un compte est déjà associé à cette connexion externe.");

    public override IdentityError InvalidUserName(string? userName) =>
        Error(nameof(InvalidUserName), "Le nom d'utilisateur n'est pas valide.");

    public override IdentityError InvalidEmail(string? email) =>
        Error(nameof(InvalidEmail), "L'adresse e-mail n'est pas valide.");

    // Le nom d'utilisateur est l'adresse e-mail : on dit la même chose pour les deux erreurs.
    public override IdentityError DuplicateUserName(string userName) =>
        Error(nameof(DuplicateUserName), "Cette adresse e-mail est déjà utilisée.");

    public override IdentityError DuplicateEmail(string email) =>
        Error(nameof(DuplicateEmail), "Cette adresse e-mail est déjà utilisée.");

    public override IdentityError InvalidRoleName(string? role) =>
        Error(nameof(InvalidRoleName), $"Le nom de rôle « {role} » n'est pas valide.");

    public override IdentityError DuplicateRoleName(string role) =>
        Error(nameof(DuplicateRoleName), $"Le rôle « {role} » existe déjà.");

    public override IdentityError UserAlreadyHasPassword() =>
        Error(nameof(UserAlreadyHasPassword), "Cet utilisateur a déjà un mot de passe.");

    public override IdentityError UserLockoutNotEnabled() =>
        Error(nameof(UserLockoutNotEnabled), "Le verrouillage n'est pas activé pour cet utilisateur.");

    public override IdentityError UserAlreadyInRole(string role) =>
        Error(nameof(UserAlreadyInRole), $"L'utilisateur a déjà le rôle « {role} ».");

    public override IdentityError UserNotInRole(string role) =>
        Error(nameof(UserNotInRole), $"L'utilisateur n'a pas le rôle « {role} ».");

    public override IdentityError PasswordTooShort(int length) =>
        Error(nameof(PasswordTooShort), PasswordRules.TooShortMessage(length));

    public override IdentityError PasswordRequiresUniqueChars(int uniqueChars) =>
        Error(nameof(PasswordRequiresUniqueChars), $"Le mot de passe doit contenir au moins {uniqueChars} caractères différents.");

    public override IdentityError PasswordRequiresNonAlphanumeric() =>
        Error(nameof(PasswordRequiresNonAlphanumeric), PasswordRules.Describe(PasswordViolation.MissingSymbol));

    public override IdentityError PasswordRequiresDigit() =>
        Error(nameof(PasswordRequiresDigit), PasswordRules.Describe(PasswordViolation.MissingDigit));

    public override IdentityError PasswordRequiresLower() =>
        Error(nameof(PasswordRequiresLower), "Le mot de passe doit contenir au moins une lettre minuscule.");

    public override IdentityError PasswordRequiresUpper() =>
        Error(nameof(PasswordRequiresUpper), "Le mot de passe doit contenir au moins une lettre majuscule.");
}
