using DvaLabs.Agent24.Application.Auth;
using Microsoft.AspNetCore.Identity;

namespace DvaLabs.Agent24.Infrastructure.Auth;

/// <summary>
/// Les deux règles de <see cref="PasswordRules"/> qu'Identity ne connaît pas et que <see cref="LetterPasswordValidator"/>
/// ne couvre pas : longueur maximale et liste noire des mots de passe courants. Les erreurs sont cumulées avec celles des
/// autres validateurs, pour que l'utilisateur voie tout ce qui manque d'un seul coup.
/// </summary>
public sealed class PasswordPolicyValidator : IPasswordValidator<ApplicationUser>
{
    public const string TooLongErrorCode = "PasswordTooLong";
    public const string TooCommonErrorCode = "PasswordTooCommon";

    public Task<IdentityResult> ValidateAsync(UserManager<ApplicationUser> manager, ApplicationUser user, string? password)
    {
        var errors = new List<IdentityError>();

        if (password is { Length: > PasswordRules.MaxLength })
            errors.Add(new IdentityError { Code = TooLongErrorCode, Description = PasswordRules.Describe(PasswordViolation.TooLong) });

        if (PasswordRules.IsCommon(password))
            errors.Add(new IdentityError { Code = TooCommonErrorCode, Description = PasswordRules.Describe(PasswordViolation.TooCommon) });

        return Task.FromResult(errors.Count == 0 ? IdentityResult.Success : IdentityResult.Failed(errors.ToArray()));
    }
}
