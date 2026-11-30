namespace DvaLabs.Agent24.Application.Auth;

/// <summary>Niveau de la jauge du mot de passe (quatre barres).</summary>
public enum PasswordStrengthLevel
{
    Weak = 0,
    Medium = 1,
    Good = 2,
    Excellent = 3
}

/// <summary>
/// Force d'un mot de passe, pour la jauge : fonction pure, sans état ni horloge. Elle informe, elle ne décide pas :
/// l'acceptation reste l'affaire de <see cref="PasswordRules"/>. Un mot de passe qui ne respecte pas les règles est « faible » ;
/// un mot de passe accepté vaut au moins « moyen ». Le JavaScript éventuel de l'interface doit appliquer la même échelle.
/// </summary>
public static class PasswordStrength
{
    /// <summary>
    /// Barème des mots de passe acceptés, un point par critère : 12 caractères ou plus, 16 ou plus, majuscule et minuscule,
    /// au moins 10 caractères différents. 0-1 point : moyen ; 2 : bon ; 3-4 : excellent. Un motif répétitif plafonne à « moyen ».
    /// </summary>
    public static PasswordStrengthLevel Evaluate(string? password)
    {
        if (string.IsNullOrEmpty(password) || !PasswordRules.IsValid(password)) return PasswordStrengthLevel.Weak;

        var points = 0;
        if (password.Length >= 12) points++;
        if (password.Length >= 16) points++;
        if (password.Any(c => char.IsUpper(c)) && password.Any(c => char.IsLower(c))) points++;
        if (password.Distinct().Count() >= 10) points++;

        var level = points switch
        {
            <= 1 => PasswordStrengthLevel.Medium,
            2 => PasswordStrengthLevel.Good,
            _ => PasswordStrengthLevel.Excellent
        };

        return IsPredictable(password) && level > PasswordStrengthLevel.Medium ? PasswordStrengthLevel.Medium : level;
    }

    /// <summary>Libellé affiché sous la jauge.</summary>
    public static string Label(PasswordStrengthLevel level) => level switch
    {
        PasswordStrengthLevel.Weak => "Niveau : faible",
        PasswordStrengthLevel.Medium => "Niveau : moyen",
        PasswordStrengthLevel.Good => "Niveau : bon",
        PasswordStrengthLevel.Excellent => "Niveau : excellent",
        _ => throw new ArgumentOutOfRangeException(nameof(level), level, null)
    };

    /// <summary>Nombre de barres allumées sur quatre (de 1 à 4).</summary>
    public static int FilledBars(PasswordStrengthLevel level) => (int)level + 1;

    /// <summary>Peu de caractères différents, quatre caractères identiques d'affilée, ou suite de quatre (abcd, 4321).</summary>
    private static bool IsPredictable(string password)
    {
        if (password.Distinct().Count() * 2 < password.Length) return true;

        var run = 1;
        var ascending = 1;
        var descending = 1;
        for (var i = 1; i < password.Length; i++)
        {
            var previous = char.ToLowerInvariant(password[i - 1]);
            var current = char.ToLowerInvariant(password[i]);

            run = current == previous ? run + 1 : 1;
            ascending = current == previous + 1 ? ascending + 1 : 1;
            descending = current == previous - 1 ? descending + 1 : 1;

            if (run >= 4 || ascending >= 4 || descending >= 4) return true;
        }

        return false;
    }
}
