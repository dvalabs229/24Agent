using System.Text.Json;

namespace DvaLabs.Agent24.Domain.Common;

/// <summary>Validation des champs JSON libres (métadonnées, référence fournisseur) : on stocke du JSON valide et borné, jamais du texte arbitraire.</summary>
public static class JsonRules
{
    /// <summary>
    /// Renvoie null pour une valeur vide, sinon la valeur inchangée si c'est du JSON valide d'au plus <paramref name="maxLength"/> caractères.
    /// Les messages d'erreur ne reprennent jamais le contenu : il peut être sensible (clés de média, données de client).
    /// </summary>
    public static string? NormalizeOptionalJson(string? value, int maxLength, string paramName)
    {
        if (string.IsNullOrWhiteSpace(value)) return null;
        if (value.Length > maxLength)
            throw new ArgumentException($"Le JSON ne doit pas dépasser {maxLength} caractères.", paramName);
        try
        {
            using var _ = JsonDocument.Parse(value);
        }
        catch (JsonException)
        {
            throw new ArgumentException("Le contenu n'est pas du JSON valide.", paramName);
        }
        return value;
    }
}
