namespace DvaLabs.Agent24.Application.Auth;

/// <summary>Règle de mot de passe non respectée.</summary>
public enum PasswordViolation
{
    TooShort,
    TooLong,
    MissingLetter,
    MissingDigit,
    MissingSymbol,
    TooCommon
}

/// <summary>
/// Source unique de la politique de mot de passe (ADR-015) : configuration Identity, validateurs, jauge et messages
/// y puisent tous. Les classes de caractères suivent celles d'Identity (chiffre = 0-9, symbole = tout caractère
/// qui n'est ni lettre ni chiffre, espace compris) pour que les deux contrôles ne se contredisent jamais.
/// </summary>
public static class PasswordRules
{
    public const int MinLength = 8;

    /// <summary>Plafond contre les mots de passe démesurés : le hachage coûte cher, il ne doit pas devenir un moyen de saturer le serveur.</summary>
    public const int MaxLength = 128;

    /// <summary>Rappel des exigences, affiché sous le champ du mot de passe.</summary>
    public static readonly string Summary =
        $"{MinLength} caractères minimum, avec au moins une lettre, un chiffre et un caractère spécial.";

    /// <summary>Mots de passe courants refusés (normalisés). Exposée pour les tests et l'administration.</summary>
    public static IReadOnlyCollection<string> CommonPasswords => CommonPasswordList.Entries;

    /// <summary>Toutes les règles non respectées, dans un ordre stable. Liste vide : le mot de passe est accepté.</summary>
    public static IReadOnlyList<PasswordViolation> Validate(string? password)
    {
        var value = password ?? string.Empty;
        var violations = new List<PasswordViolation>();

        // Même test qu'Identity : une chaîne d'espaces est trop courte quelle que soit sa longueur.
        if (string.IsNullOrWhiteSpace(value) || value.Length < MinLength) violations.Add(PasswordViolation.TooShort);
        if (value.Length > MaxLength) violations.Add(PasswordViolation.TooLong);
        if (!HasLetter(value)) violations.Add(PasswordViolation.MissingLetter);
        if (!HasDigit(value)) violations.Add(PasswordViolation.MissingDigit);
        if (!HasSymbol(value)) violations.Add(PasswordViolation.MissingSymbol);
        if (IsCommon(value)) violations.Add(PasswordViolation.TooCommon);

        return violations;
    }

    public static bool IsValid(string? password) => Validate(password).Count == 0;

    public static bool HasLetter(string? password) => password is not null && password.Any(c => char.IsLetter(c));

    public static bool HasDigit(string? password) => password is not null && password.Any(c => c is >= '0' and <= '9');

    public static bool HasSymbol(string? password) => password is not null && password.Any(c => !char.IsLetterOrDigit(c));

    /// <summary>
    /// Vrai si le mot de passe figure dans la liste noire, casse, accents et variantes simples compris
    /// (« Password1! », « P@ssw0rd »). Un mot de passe plus long que <see cref="MaxLength"/> est déjà refusé : inutile de le normaliser.
    /// </summary>
    public static bool IsCommon(string? password)
    {
        if (string.IsNullOrWhiteSpace(password) || password.Length > MaxLength) return false;

        foreach (var candidate in CommonPasswordList.Candidates(password))
        {
            if (CommonPasswordList.Entries.Contains(candidate)) return true;
        }

        return false;
    }

    /// <summary>Message d'interface (français) d'une règle non respectée.</summary>
    public static string Describe(PasswordViolation violation) => violation switch
    {
        PasswordViolation.TooShort => TooShortMessage(MinLength),
        PasswordViolation.TooLong => $"Le mot de passe ne doit pas dépasser {MaxLength} caractères.",
        PasswordViolation.MissingLetter => "Le mot de passe doit contenir au moins une lettre.",
        PasswordViolation.MissingDigit => "Le mot de passe doit contenir au moins un chiffre.",
        PasswordViolation.MissingSymbol => "Le mot de passe doit contenir au moins un caractère spécial (par exemple ! ou @).",
        PasswordViolation.TooCommon => "Ce mot de passe est trop courant. Choisissez-en un moins prévisible.",
        _ => throw new ArgumentOutOfRangeException(nameof(violation), violation, null)
    };

    /// <summary>Message de longueur minimale ; la longueur est un paramètre car Identity la transmet à son describer.</summary>
    public static string TooShortMessage(int minLength) => $"Le mot de passe doit contenir au moins {minLength} caractères.";
}
