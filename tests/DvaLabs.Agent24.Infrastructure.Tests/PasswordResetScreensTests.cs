using DvaLabs.Agent24.Application.Auth;

namespace DvaLabs.Agent24.Infrastructure.Tests;

/// <summary>Règles de l'écran « Nouveau mot de passe » (A4.2b) : contrôle de la saisie et lecture du lien.</summary>
public sealed class PasswordResetScreensTests
{
    private const string Good = "N0uveau!Secret";

    // ───────────── Saisie : nouveau mot de passe + confirmation ─────────────

    [Fact]
    public void A_compliant_password_with_a_matching_confirmation_is_valid()
    {
        var check = NewPasswordCheck.Evaluate(Good, Good);

        Assert.True(check.IsValid);
        Assert.False(check.PasswordMissing);
        Assert.False(check.ConfirmationMissing);
        Assert.False(check.Mismatch);
        Assert.Empty(check.RuleMessages);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    public void A_missing_password_is_reported_without_listing_the_rules(string? password)
    {
        var check = NewPasswordCheck.Evaluate(password, Good);

        Assert.False(check.IsValid);
        Assert.True(check.PasswordMissing);
        Assert.Empty(check.RuleMessages);
        Assert.False(check.Mismatch); // « obligatoire » suffit : pas de second message
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    public void A_missing_confirmation_is_reported_but_not_as_a_mismatch(string? confirmation)
    {
        var check = NewPasswordCheck.Evaluate(Good, confirmation);

        Assert.False(check.IsValid);
        Assert.True(check.ConfirmationMissing);
        Assert.False(check.Mismatch);
    }

    [Fact]
    public void Different_entries_are_a_mismatch_and_the_comparison_is_case_sensitive()
    {
        Assert.True(NewPasswordCheck.Evaluate(Good, "N0uveau!secret").Mismatch);
        Assert.True(NewPasswordCheck.Evaluate(Good, Good + " ").Mismatch);
        Assert.False(NewPasswordCheck.Evaluate(Good, Good).Mismatch);
    }

    [Fact]
    public void A_password_breaking_the_policy_lists_every_broken_rule_in_french()
    {
        var check = NewPasswordCheck.Evaluate("abc", "abc");

        Assert.False(check.IsValid);
        Assert.False(check.Mismatch);
        Assert.True(check.RuleMessages.Count > 1);
        Assert.Equal(PasswordRules.Validate("abc").Select(PasswordRules.Describe), check.RuleMessages);
    }

    [Fact]
    public void A_weak_password_and_a_mismatch_are_both_reported()
    {
        var check = NewPasswordCheck.Evaluate("abc", "abd");

        Assert.NotEmpty(check.RuleMessages);
        Assert.True(check.Mismatch);
    }

    // ───────────── Lien : identifiant du compte ─────────────

    [Fact]
    public void The_user_id_written_in_the_link_is_read_back()
    {
        var id = Guid.NewGuid();

        Assert.True(PasswordResetLink.TryParseUserId(id.ToString("N"), out var parsed));
        Assert.Equal(id, parsed);
        Assert.True(PasswordResetLink.TryParseUserId(id.ToString("N").ToUpperInvariant(), out parsed));
        Assert.Equal(id, parsed);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("pas-un-guid")]
    [InlineData("0123456789abcdef0123456789abcde")]    // 31 caractères
    [InlineData("0123456789abcdef0123456789abcdef0")]  // 33 caractères
    [InlineData("0123456789abcdef0123456789abcdeg")]   // caractère non hexadécimal
    [InlineData("00000000000000000000000000000000")]   // identifiant vide
    [InlineData("00000000-0000-0000-0000-000000000001")] // avec tirets : ce n'est pas le format du lien
    public void A_missing_malformed_or_empty_user_id_is_refused(string? value)
    {
        Assert.False(PasswordResetLink.TryParseUserId(value, out var parsed));
        Assert.Equal(Guid.Empty, parsed);
    }
}
