using DvaLabs.Agent24.Application.Auth;

namespace DvaLabs.Agent24.Infrastructure.Tests;

/// <summary>Jauge de force du mot de passe (A3.1) : quatre niveaux, fonction pure.</summary>
public sealed class PasswordStrengthTests
{
    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("court")]            // règles non respectées : trop court
    [InlineData("abcdefgh")]         // ni chiffre ni caractère spécial
    [InlineData("Password1!")]       // mot de passe courant
    [InlineData("Aa1!")]
    public void A_password_that_breaks_the_rules_is_weak(string? password)
    {
        Assert.Equal(PasswordStrengthLevel.Weak, PasswordStrength.Evaluate(password));
    }

    [Theory]
    [InlineData("k9#Vq2!m")]         // minimum accepté : 8 caractères
    [InlineData("Zx8#kLm2")]
    [InlineData("kolo-paxu-7")]      // 11 caractères : le palier de 12 n'est pas atteint
    public void An_accepted_but_short_password_is_medium(string password)
    {
        Assert.Equal(PasswordStrengthLevel.Medium, PasswordStrength.Evaluate(password));
    }

    [Theory]
    [InlineData("kolo-paxu-72")]     // 12 caractères, 10 différents, une seule casse
    [InlineData("kolo-paxu-72-wb")]  // 15 caractères : le palier de 16 n'est pas atteint
    [InlineData("tR7&pLq3vN")]       // 10 caractères mais casse mixte et 10 différents
    public void A_longer_or_more_varied_password_is_good(string password)
    {
        Assert.Equal(PasswordStrengthLevel.Good, PasswordStrength.Evaluate(password));
    }

    [Theory]
    [InlineData("kolo-paxu-72-wbn")] // 16 caractères
    [InlineData("Tr0ub4dor&3xK9#mQz")]
    [InlineData("Correct-Horse-Battery-9")]
    [InlineData("Str0ng!Passw0rd")]
    public void A_long_and_varied_password_is_excellent(string password)
    {
        Assert.Equal(PasswordStrengthLevel.Excellent, PasswordStrength.Evaluate(password));
    }

    [Theory]
    [InlineData("Aa1!Aa1!Aa1!Aa1!Aa1!")]   // 20 caractères, 4 différents : répétitif
    [InlineData("Zq7#Wwwwk4Ms!Lp8")]       // quatre « w » d'affilée
    [InlineData("Xk9!abcd7Qm#pLz2")]       // suite alphabétique abcd
    [InlineData("Xk9!1234Qm#pLz2")]        // suite de chiffres 1234
    [InlineData("Xk9!4321Qm#pLz2x")]       // suite décroissante 4321
    public void A_predictable_pattern_caps_the_level_at_medium(string password)
    {
        Assert.Equal(PasswordStrengthLevel.Medium, PasswordStrength.Evaluate(password));
    }

    [Fact]
    public void The_evaluation_is_pure()
    {
        Assert.Equal(PasswordStrength.Evaluate("Tr0ub4dor&3xK9#mQz"), PasswordStrength.Evaluate("Tr0ub4dor&3xK9#mQz"));
    }

    [Theory]
    [InlineData(PasswordStrengthLevel.Weak, "Niveau : faible")]
    [InlineData(PasswordStrengthLevel.Medium, "Niveau : moyen")]
    [InlineData(PasswordStrengthLevel.Good, "Niveau : bon")]
    [InlineData(PasswordStrengthLevel.Excellent, "Niveau : excellent")]
    public void Each_level_has_its_label(PasswordStrengthLevel level, string expected)
    {
        Assert.Equal(expected, PasswordStrength.Label(level));
    }

    [Theory]
    [InlineData(PasswordStrengthLevel.Weak, 1)]
    [InlineData(PasswordStrengthLevel.Medium, 2)]
    [InlineData(PasswordStrengthLevel.Good, 3)]
    [InlineData(PasswordStrengthLevel.Excellent, 4)]
    public void Each_level_lights_its_bars_out_of_four(PasswordStrengthLevel level, int bars)
    {
        Assert.Equal(bars, PasswordStrength.FilledBars(level));
    }

    [Fact]
    public void An_unknown_level_has_no_label()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => PasswordStrength.Label((PasswordStrengthLevel)99));
    }
}
