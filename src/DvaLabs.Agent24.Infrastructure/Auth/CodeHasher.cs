using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using DvaLabs.Agent24.Application.Auth;
using DvaLabs.Agent24.Domain;
using DvaLabs.Agent24.Infrastructure.Options;
using Microsoft.Extensions.Options;

namespace DvaLabs.Agent24.Infrastructure.Auth;

/// <summary>
/// Génère et vérifie les codes à 6 chiffres. Seul le HMAC-SHA256 du code est stocké ; le secret (Auth:CodePepper) vit
/// hors de la base. Le haché est lié à l'utilisateur et à l'usage : le code d'un compte ne peut pas servir pour un autre.
/// Sans état : singleton.
/// </summary>
public sealed class CodeHasher
{
    // 10^CodeLength : l'espace des codes. À garder cohérent avec ActivationCodePolicy.CodeLength (6).
    private const int CodeSpace = 1_000_000;

    private readonly byte[] _key;

    public CodeHasher(IOptions<AuthOptions> options)
    {
        var pepper = options.Value.CodePepper;
        if (string.IsNullOrWhiteSpace(pepper) || pepper.Length < AuthOptions.CodePepperMinLength)
            throw new InvalidOperationException($"Auth:CodePepper doit contenir au moins {AuthOptions.CodePepperMinLength} caractères.");

        _key = Encoding.UTF8.GetBytes(pepper);
    }

    /// <summary>Code à 6 chiffres tiré avec le générateur cryptographique (uniforme, sans biais de modulo), zéros initiaux conservés.</summary>
    public static string GenerateCode() =>
        RandomNumberGenerator.GetInt32(0, CodeSpace).ToString("D" + ActivationCodePolicy.CodeLength, CultureInfo.InvariantCulture);

    /// <summary>
    /// Nettoie la saisie (espaces retirés : « 123 456 » est accepté) et exige exactement 6 chiffres ASCII.
    /// Faux si la saisie est mal formée : aucun essai n'a alors été « deviné ».
    /// </summary>
    public static bool TryNormalize(string? input, out string code)
    {
        code = string.Empty;
        if (string.IsNullOrWhiteSpace(input)) return false;

        var cleaned = new string(input.Where(c => !char.IsWhiteSpace(c)).ToArray());
        if (cleaned.Length != ActivationCodePolicy.CodeLength || cleaned.Any(c => c is < '0' or > '9'))
            return false;

        code = cleaned;
        return true;
    }

    /// <summary>HMAC-SHA256 (hexadécimal minuscule, 64 caractères) de « usage : utilisateur : code ».</summary>
    public string Hash(AuthCodePurpose purpose, Guid userId, string code)
    {
        var data = Encoding.UTF8.GetBytes($"{(int)purpose}:{userId:N}:{code}");
        return Convert.ToHexStringLower(HMACSHA256.HashData(_key, data));
    }

    /// <summary>
    /// HMAC-SHA256 (hexadécimal minuscule, 64 caractères) d'une adresse e-mail déjà normalisée : sert à suivre le délai de
    /// réinitialisation par adresse sans conserver l'adresse. Le secret empêche de retrouver les adresses en essayant
    /// des candidats si la base fuyait. Le préfixe distingue ce haché de ceux des codes (même clé, entrées différentes).
    /// </summary>
    public string HashAddress(string normalizedAddress)
    {
        var data = Encoding.UTF8.GetBytes($"address:{normalizedAddress}");
        return Convert.ToHexStringLower(HMACSHA256.HashData(_key, data));
    }

    /// <summary>Compare à temps constant (le temps de réponse ne révèle pas combien de caractères coïncident).</summary>
    public bool Verify(AuthCodePurpose purpose, Guid userId, string code, string storedHash)
    {
        var candidate = Encoding.ASCII.GetBytes(Hash(purpose, userId, code));
        var stored = Encoding.UTF8.GetBytes(storedHash ?? string.Empty);
        // FixedTimeEquals renvoie false (sans exception) si les longueurs diffèrent : un haché tronqué ou vide ne passe jamais.
        return CryptographicOperations.FixedTimeEquals(candidate, stored);
    }
}
