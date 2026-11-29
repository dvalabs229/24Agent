using System.Text;

namespace DvaLabs.Agent24.Domain.Common;

/// <summary>
/// Normalisation du texte pour la recherche dans le catalogue : minuscules, accents retirés, espaces simplifiés.
/// Écrite à la main (table d'accents français et usuels) plutôt que via Unicode/ICU : même résultat partout,
/// sans extension PostgreSQL (unaccent) ni dépendance à la culture du serveur.
/// </summary>
public static class SearchText
{
    public const int MaxQueryWords = 8;

    private static readonly char[] Separators =
        [' ', '\t', '\r', '\n', ' ', '\'', ',', ';', ':', '!', '?', '(', ')', '"', '«', '»'];

    /// <summary>Texte « de comparaison » : minuscules, sans accents, espaces simples. Chaîne vide si rien.</summary>
    public static string Normalize(string? value)
    {
        if (string.IsNullOrWhiteSpace(value)) return string.Empty;

        var sb = new StringBuilder(value.Length);
        var previousWasSpace = true; // évite les espaces en tête
        foreach (var raw in value)
        {
            var c = char.ToLowerInvariant(raw);
            if (char.IsWhiteSpace(c))
            {
                if (!previousWasSpace) sb.Append(' ');
                previousWasSpace = true;
                continue;
            }

            previousWasSpace = false;
            switch (c)
            {
                case 'à' or 'á' or 'â' or 'ã' or 'ä' or 'å': sb.Append('a'); break;
                case 'ç': sb.Append('c'); break;
                case 'è' or 'é' or 'ê' or 'ë': sb.Append('e'); break;
                case 'ì' or 'í' or 'î' or 'ï': sb.Append('i'); break;
                case 'ñ': sb.Append('n'); break;
                case 'ò' or 'ó' or 'ô' or 'õ' or 'ö': sb.Append('o'); break;
                case 'ù' or 'ú' or 'û' or 'ü': sb.Append('u'); break;
                case 'ý' or 'ÿ': sb.Append('y'); break;
                case 'œ': sb.Append("oe"); break;
                case 'æ': sb.Append("ae"); break;
                case '’' or '‘': sb.Append('\''); break;
                default: sb.Append(c); break;
            }
        }

        if (sb.Length > 0 && sb[^1] == ' ') sb.Length--;
        return sb.ToString();
    }

    /// <summary>
    /// Mots à chercher dans une requête : normalisés, sans doublon, ramenés à leur racine (voir <see cref="Stem"/>), sans lettres isolées,
    /// au plus <see cref="MaxQueryWords"/>. Liste vide pour une requête vide.
    /// </summary>
    public static IReadOnlyList<string> QueryWords(string? query)
    {
        var normalized = Normalize(query);
        if (normalized.Length == 0) return [];

        return normalized
            .Split(Separators, StringSplitOptions.RemoveEmptyEntries)
            .Select(w => Stem(w.Trim('.')))
            // Les lettres isolées viennent des élisions (« l'iPhone » → « l », « iphon ») et fausseraient la recherche ; les chiffres seuls restent (« taille 5 »).
            .Where(w => w.Length > 1 || (w.Length == 1 && char.IsDigit(w[0])))
            .Distinct()
            .Take(MaxQueryWords)
            .ToList();
    }

    /// <summary>
    /// Racine très simple pour que « noires » retrouve « Nike Air noire » : retire un « s » ou « x » final (mot de plus de 3 lettres),
    /// puis un « e » final (mot de plus de 4 lettres). La recherche se fait par « contient », donc « noir » trouve aussi noir, noire, noires.
    /// Heuristique pour le français ; ce n'est pas un vrai lemmatiseur.
    /// </summary>
    public static string Stem(string word)
    {
        if (word.Length > 3 && (word[^1] == 's' || word[^1] == 'x')) word = word[..^1];
        if (word.Length > 4 && word[^1] == 'e') word = word[..^1];
        return word;
    }
}
