using DvaLabs.Agent24.Application.Auth;
using DvaLabs.Agent24.Infrastructure.Auth;
using Microsoft.AspNetCore.Identity;
using Microsoft.Extensions.DependencyInjection;

namespace DvaLabs.Agent24.Infrastructure.Tests;

/// <summary>Options Identity et validateurs de mot de passe (A3.1), exercés comme en production.</summary>
public sealed class IdentityPasswordPolicyTests : IDisposable
{
    private readonly IdentityTestHost _host = new();

    public void Dispose() => _host.Dispose();

    /// <summary>Passe le mot de passe dans tous les validateurs de UserManager, comme CreateAsync, sans toucher à la base.</summary>
    private async Task<IReadOnlyList<IdentityError>> ErrorsFor(string? password)
    {
        using var scope = _host.Provider.CreateScope();
        var manager = scope.ServiceProvider.GetRequiredService<UserManager<ApplicationUser>>();

        var errors = new List<IdentityError>();
        foreach (var validator in manager.PasswordValidators)
        {
            var result = await validator.ValidateAsync(manager, new ApplicationUser(), password);
            errors.AddRange(result.Errors);
        }
        return errors;
    }

    private async Task<string[]> CodesFor(string? password) =>
        (await ErrorsFor(password)).Select(e => e.Code).OrderBy(c => c, StringComparer.Ordinal).ToArray();

    // --- Options ---

    [Fact]
    public void Identity_options_apply_the_password_rules_and_require_a_confirmed_account()
    {
        var options = new IdentityOptions();

        AuthSetup.ConfigureIdentity(options);

        Assert.Equal(8, options.Password.RequiredLength);
        Assert.Equal(PasswordRules.MinLength, options.Password.RequiredLength);
        Assert.True(options.Password.RequireDigit);
        Assert.True(options.Password.RequireNonAlphanumeric);
        Assert.False(options.Password.RequireUppercase);
        Assert.False(options.Password.RequireLowercase);
        Assert.True(options.SignIn.RequireConfirmedAccount);
        Assert.True(options.User.RequireUniqueEmail);
        Assert.Equal(5, options.Lockout.MaxFailedAccessAttempts);
        Assert.Equal(TimeSpan.FromMinutes(10), options.Lockout.DefaultLockoutTimeSpan);
    }

    [Fact]
    public void The_registered_user_manager_uses_those_options_and_the_two_custom_validators()
    {
        using var scope = _host.Provider.CreateScope();
        var manager = scope.ServiceProvider.GetRequiredService<UserManager<ApplicationUser>>();

        Assert.Equal(8, manager.Options.Password.RequiredLength);
        Assert.True(manager.Options.SignIn.RequireConfirmedAccount);
        Assert.Contains(manager.PasswordValidators, v => v is LetterPasswordValidator);
        Assert.Contains(manager.PasswordValidators, v => v is PasswordPolicyValidator);
    }

    [Fact]
    public void Roles_are_supported_by_the_user_store()
    {
        using var scope = _host.Provider.CreateScope();
        var manager = scope.ServiceProvider.GetRequiredService<UserManager<ApplicationUser>>();

        // Sans AddRoles avant les stores EF, le store ne gère pas les rôles et AddToRoleAsync échouerait en production.
        Assert.True(manager.SupportsUserRole);
    }

    // --- Mots de passe acceptés ---

    [Theory]
    [InlineData("Str0ng!Passw0rd")]
    [InlineData("k9#Vq2!m")]              // 8 caractères : le minimum
    [InlineData("kolo paxu 7")]
    [InlineData("alllowercase9!")]        // ni majuscule ni minuscule ne sont exigées en particulier
    [InlineData("ALLUPPERCASE9!")]
    public async Task A_compliant_password_passes_every_validator(string password)
    {
        Assert.Empty(await ErrorsFor(password));
    }

    [Fact]
    public async Task A_password_of_exactly_128_characters_passes()
    {
        Assert.Empty(await ErrorsFor("a1!" + new string('x', 125)));
    }

    // --- Mots de passe refusés ---

    [Fact]
    public async Task A_password_of_7_characters_is_refused_as_too_short()
    {
        Assert.Equal(new[] { "PasswordTooShort" }, await CodesFor("a1!xxxx"));
    }

    [Fact]
    public async Task A_password_without_a_letter_is_refused_by_the_letter_validator()
    {
        var errors = await ErrorsFor("40291!73");

        var error = Assert.Single(errors);
        Assert.Equal(LetterPasswordValidator.ErrorCode, error.Code);
        Assert.Equal("Le mot de passe doit contenir au moins une lettre.", error.Description);
    }

    [Fact]
    public async Task A_password_without_a_digit_is_refused()
    {
        Assert.Equal(new[] { "PasswordRequiresDigit" }, await CodesFor("kolopaxu!"));
    }

    [Fact]
    public async Task A_password_without_a_special_character_is_refused()
    {
        Assert.Equal(new[] { "PasswordRequiresNonAlphanumeric" }, await CodesFor("kolopaxu7"));
    }

    [Fact]
    public async Task A_password_of_129_characters_is_refused_as_too_long()
    {
        var errors = await ErrorsFor("a1!" + new string('x', 126));

        var error = Assert.Single(errors);
        Assert.Equal(PasswordPolicyValidator.TooLongErrorCode, error.Code);
        Assert.Equal("Le mot de passe ne doit pas dépasser 128 caractères.", error.Description);
    }

    [Theory]
    [InlineData("Password1!")]
    [InlineData("P@ssw0rd2024!")]
    [InlineData("MotDePasse1!")]
    public async Task A_common_password_is_refused_even_when_it_meets_the_composition_rules(string password)
    {
        var errors = await ErrorsFor(password);

        var error = Assert.Single(errors);
        Assert.Equal(PasswordPolicyValidator.TooCommonErrorCode, error.Code);
        Assert.Equal("Ce mot de passe est trop courant. Choisissez-en un moins prévisible.", error.Description);
    }

    [Fact]
    public async Task Every_broken_rule_is_reported_together_in_french()
    {
        var errors = await ErrorsFor("password");

        Assert.Equal(
            new[] { "PasswordRequiresDigit", "PasswordRequiresNonAlphanumeric", PasswordPolicyValidator.TooCommonErrorCode },
            errors.Select(e => e.Code).OrderBy(c => c, StringComparer.Ordinal).ToArray());
        Assert.All(errors, e => Assert.Matches("^(Le|Ce) mot de passe", e.Description));
    }

    [Fact]
    public async Task A_missing_password_is_refused_without_an_exception()
    {
        var codes = await CodesFor(null);

        Assert.Contains("PasswordTooShort", codes);
        Assert.Contains(LetterPasswordValidator.ErrorCode, codes);
    }

    [Fact]
    public async Task The_letter_validator_alone_accepts_and_refuses()
    {
        using var scope = _host.Provider.CreateScope();
        var manager = scope.ServiceProvider.GetRequiredService<UserManager<ApplicationUser>>();
        var validator = new LetterPasswordValidator();

        Assert.True((await validator.ValidateAsync(manager, new ApplicationUser(), "1234!5678a")).Succeeded);
        Assert.False((await validator.ValidateAsync(manager, new ApplicationUser(), "1234!5678")).Succeeded);
        Assert.False((await validator.ValidateAsync(manager, new ApplicationUser(), null)).Succeeded);
    }

    [Fact]
    public async Task The_policy_validator_alone_accepts_and_refuses()
    {
        using var scope = _host.Provider.CreateScope();
        var manager = scope.ServiceProvider.GetRequiredService<UserManager<ApplicationUser>>();
        var validator = new PasswordPolicyValidator();

        Assert.True((await validator.ValidateAsync(manager, new ApplicationUser(), "k9#Vq2!m")).Succeeded);
        Assert.False((await validator.ValidateAsync(manager, new ApplicationUser(), "Password1!")).Succeeded);
        Assert.False((await validator.ValidateAsync(manager, new ApplicationUser(), "a1!" + new string('x', 126))).Succeeded);
        Assert.True((await validator.ValidateAsync(manager, new ApplicationUser(), null)).Succeeded);
    }
}
