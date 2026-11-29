using System.Globalization;

namespace DvaLabs.Agent24.Application.Common;

/// <summary>
/// Affichage d'un montant à la française : espace insécable entre les milliers, virgule décimale,
/// sans décimales pour les monnaies qui n'en ont pas (FCFA). Indépendant de la culture du serveur.
/// </summary>
public static class MoneyFormat
{
    private static readonly HashSet<string> NoDecimals = ["XOF", "XAF", "JPY", "KRW"];

    public static string Format(decimal amount, string currency)
    {
        var code = (currency ?? string.Empty).Trim().ToUpperInvariant();
        var text = amount.ToString(NoDecimals.Contains(code) ? "N0" : "N2", CultureInfo.InvariantCulture)
            .Replace(',', ' ')
            .Replace('.', ',');
        return $"{text} {Symbol(code)}";
    }

    private static string Symbol(string code) => code switch
    {
        "XOF" or "XAF" => "FCFA",
        "EUR" => "€",
        _ => code,
    };
}
