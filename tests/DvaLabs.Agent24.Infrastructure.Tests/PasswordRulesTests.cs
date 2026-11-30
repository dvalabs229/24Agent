using System.Text.RegularExpressions;
using DvaLabs.Agent24.Application.Auth;

namespace DvaLabs.Agent24.Infrastructure.Tests;

/// <summary>Politique de mot de passe (A3.1) : limites, règles de composition, liste noire et messages.</summary>
public sealed class PasswordRulesTests
{
    /// <summary>Mot de passe de la longueur voulue qui respecte toutes les règles (lettre, chiffre, symbole, pas courant).</summary>
    private static string OfLength(int length) => "a1!" + new string('x', length - 3);

    private static PasswordViolation[] Violations(string? password) => PasswordRules.Validate(password).ToArray();

    // --- Limites ---

    [Fact]
    public void The_limits_are_8_and_128_characters()
    {
        Assert.Equal(8, PasswordRules.MinLength);
        Assert.Equal(128, PasswordRules.MaxLength);
    }

    [Theory]
    [InlineData(8)]
    [InlineData(9)]
    [InlineData(64)]
    [InlineData(128)]
    public void A_password_within_the_limits_is_accepted(int length)
    {
        var password = OfLength(length);

        Assert.Equal(length, password.Length);
        Assert.Empty(Violations(password));
        Assert.True(PasswordRules.IsValid(password));
    }

    [Fact]
    public void A_password_of_7_characters_is_too_short()
    {
        Assert.Equal(new[] { PasswordViolation.TooShort }, Violations(OfLength(7)));
    }

    [Fact]
    public void A_password_of_129_characters_is_too_long()
    {
        Assert.Equal(new[] { PasswordViolation.TooLong }, Violations(OfLength(129)));
        Assert.Equal(new[] { PasswordViolation.TooLong }, Violations(OfLength(5000)));
    }

    // --- Composition ---

    [Fact]
    public void A_password_without_a_letter_is_refused()
    {
        Assert.Equal(new[] { PasswordViolation.MissingLetter }, Violations("40291!73"));
    }

    [Fact]
    public void A_password_without_a_digit_is_refused()
    {
        Assert.Equal(new[] { PasswordViolation.MissingDigit }, Violations("kolopaxu!"));
    }

    [Fact]
    public void A_password_without_a_special_character_is_refused()
    {
        Assert.Equal(new[] { PasswordViolation.MissingSymbol }, Violations("kolopaxu7"));
    }

    [Fact]
    public void An_empty_or_missing_password_breaks_every_composition_rule()
    {
        PasswordViolation[] expected =
        [
            PasswordViolation.TooShort, PasswordViolation.MissingLetter,
            PasswordViolation.MissingDigit, PasswordViolation.MissingSymbol
        ];

        Assert.Equal(expected, Violations(""));
        Assert.Equal(expected, Violations(null));
    }

    [Fact]
    public void A_string_of_spaces_is_too_short_whatever_its_length()
    {
        // Même comportement qu'Identity : les espaces seuls ne font pas un mot de passe.
        Assert.Contains(PasswordViolation.TooShort, Violations("            "));
    }

    [Fact]
    public void All_the_broken_rules_are_reported_at_once()
    {
        Assert.Equal(
            new[] { PasswordViolation.MissingDigit, PasswordViolation.MissingSymbol, PasswordViolation.TooCommon },
            Violations("password"));
    }

    [Fact]
    public void Accented_letters_count_as_letters_and_uppercase_is_not_required()
    {
        Assert.Empty(Violations("Élodie#42"));
        Assert.Empty(Violations("élodie#42"));
        Assert.Empty(Violations("ÉLODIE#42"));
    }

    [Fact]
    public void A_space_counts_as_a_special_character_like_in_Identity()
    {
        Assert.Empty(Violations("kolo paxu 7"));
    }

    // --- Liste noire ---

    [Theory]
    [InlineData("Password1!")]
    [InlineData("PASSWORD")]
    [InlineData("p@ssw0rd")]
    [InlineData("P@ssw0rd2024!")]
    [InlineData("MotDePasse1!")]
    [InlineData("Mot de passe 2024")]
    [InlineData("Azerty123!")]
    [InlineData("Soleil2024!")]
    [InlineData("Bénin#2024")]
    [InlineData("24Agent!")]
    [InlineData("Qwerty!2")]
    [InlineData("Hello World 7!")]
    public void Common_passwords_are_refused_whatever_the_case_the_accents_or_the_simple_variants(string password)
    {
        Assert.True(PasswordRules.IsCommon(password));
        Assert.Contains(PasswordViolation.TooCommon, Violations(password));
        Assert.False(PasswordRules.IsValid(password));
    }

    [Theory]
    [InlineData("Str0ng!Passw0rd")]
    [InlineData("k9#Vq2!m")]
    [InlineData("Correct-Horse-Battery-9")]
    [InlineData("tR7&pLq3vN")]
    [InlineData("Élodie#42")]
    [InlineData("")]
    [InlineData(null)]
    public void Uncommon_passwords_are_not_flagged(string? password)
    {
        Assert.False(PasswordRules.IsCommon(password));
    }

    [Fact]
    public void A_common_word_inside_a_longer_password_is_not_enough_to_refuse_it()
    {
        // La liste noire compare des mots de passe entiers (variantes simples comprises), pas des morceaux.
        Assert.False(PasswordRules.IsCommon("Dragon$Fire9"));
        Assert.Empty(Violations("Dragon$Fire9"));
    }

    [Fact]
    public void The_blacklist_holds_300_to_500_entries()
    {
        Assert.InRange(PasswordRules.CommonPasswords.Count, 300, 500);
    }

    [Fact]
    public void Every_blacklist_entry_is_normalized_and_detected_by_the_check()
    {
        foreach (var entry in PasswordRules.CommonPasswords)
        {
            Assert.Matches(new Regex("^[a-z0-9]{4,}$"), entry);
            Assert.True(PasswordRules.IsCommon(entry), entry);
        }
    }

    [Fact]
    public void A_huge_input_is_not_normalized_and_is_not_reported_as_common()
    {
        // Déjà refusé par la longueur maximale : on ne dépense pas de calcul sur 100 000 caractères.
        Assert.False(PasswordRules.IsCommon(new string('a', 100_000)));
    }

    // --- Messages ---

    [Theory]
    [InlineData(PasswordViolation.TooShort, "Le mot de passe doit contenir au moins 8 caractères.")]
    [InlineData(PasswordViolation.TooLong, "Le mot de passe ne doit pas dépasser 128 caractères.")]
    [InlineData(PasswordViolation.MissingLetter, "Le mot de passe doit contenir au moins une lettre.")]
    [InlineData(PasswordViolation.MissingDigit, "Le mot de passe doit contenir au moins un chiffre.")]
    [InlineData(PasswordViolation.MissingSymbol, "Le mot de passe doit contenir au moins un caractère spécial (par exemple ! ou @).")]
    [InlineData(PasswordViolation.TooCommon, "Ce mot de passe est trop courant. Choisissez-en un moins prévisible.")]
    public void Each_rule_has_its_french_message(PasswordViolation violation, string expected)
    {
        Assert.Equal(expected, PasswordRules.Describe(violation));
    }

    [Fact]
    public void The_summary_states_the_requirements()
    {
        Assert.Equal("8 caractères minimum, avec au moins une lettre, un chiffre et un caractère spécial.", PasswordRules.Summary);
    }

    [Fact]
    public void An_unknown_violation_has_no_message()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => PasswordRules.Describe((PasswordViolation)99));
    }
}
