namespace DvaLabs.Agent24.Infrastructure.Wuzapi;

/// <summary>Numéro saisi par un humain → chiffres seuls avec indicatif (format attendu par le jumelage : E.164 sans « + »).</summary>
public static class PairingPhoneNumber
{
    private const int MinDigits = 8;
    private const int MaxDigits = 15; // plafond E.164

    public static bool TryNormalize(string? input, out string digits)
    {
        digits = string.Empty;
        if (string.IsNullOrWhiteSpace(input)) return false;

        var trimmed = input.Trim();
        var buffer = new System.Text.StringBuilder(trimmed.Length);
        for (var i = 0; i < trimmed.Length; i++)
        {
            var c = trimmed[i];
            if (char.IsAsciiDigit(c)) buffer.Append(c);
            else if (c == '+' && i == 0) continue;                       // « + » initial accepté
            else if (c is ' ' or '-' or '.' or '(' or ')') continue;     // séparateurs usuels
            else return false;                                           // lettres, symboles : refusé
        }

        if (buffer.Length is < MinDigits or > MaxDigits) return false;
        digits = buffer.ToString();
        return true;
    }
}
