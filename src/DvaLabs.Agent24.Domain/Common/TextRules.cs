namespace DvaLabs.Agent24.Domain.Common;

/// <summary>Nettoyage commun des champs texte libres des paramètres. Les messages sont destinés à l'écran (français, sans nom de paramètre).</summary>
internal static class TextRules
{
    /// <summary>Texte nettoyé, ou null s'il est vide. <paramref name="subject"/> est le sujet de la phrase d'erreur (« Le ton », « Les politiques »...).</summary>
    public static string? CleanOptional(string? value, int maxLength, string subject)
    {
        var trimmed = value?.Trim();
        if (string.IsNullOrEmpty(trimmed)) return null;
        if (trimmed.Length > maxLength)
            throw new ArgumentException($"{subject} : {maxLength} caractères au maximum.");
        return trimmed;
    }

    /// <summary>Texte obligatoire nettoyé.</summary>
    public static string CleanRequired(string? value, int maxLength, string subject, string requiredMessage)
    {
        var trimmed = value?.Trim();
        if (string.IsNullOrEmpty(trimmed))
            throw new ArgumentException(requiredMessage);
        if (trimmed.Length > maxLength)
            throw new ArgumentException($"{subject} : {maxLength} caractères au maximum.");
        return trimmed;
    }
}
