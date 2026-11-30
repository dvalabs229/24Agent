using DvaLabs.Agent24.Application.Auth;
using Microsoft.AspNetCore.Identity;

namespace DvaLabs.Agent24.Infrastructure.Auth;

/// <summary>
/// Exige au moins une lettre : Identity sait exiger majuscule, minuscule, chiffre et symbole, mais pas « une lettre,
/// de casse indifférente » (ADR-015). Sans ce validateur, « 12345678! » passerait.
/// </summary>
public sealed class LetterPasswordValidator : IPasswordValidator<ApplicationUser>
{
    public const string ErrorCode = "PasswordRequiresLetter";

    public Task<IdentityResult> ValidateAsync(UserManager<ApplicationUser> manager, ApplicationUser user, string? password)
    {
        if (PasswordRules.HasLetter(password)) return Task.FromResult(IdentityResult.Success);

        return Task.FromResult(IdentityResult.Failed(new IdentityError
        {
            Code = ErrorCode,
            Description = PasswordRules.Describe(PasswordViolation.MissingLetter)
        }));
    }
}
