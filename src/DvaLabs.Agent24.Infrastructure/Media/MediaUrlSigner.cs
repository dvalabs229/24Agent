using System.Buffers.Text;
using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using DvaLabs.Agent24.Application.Abstractions;
using DvaLabs.Agent24.Application.Media;
using DvaLabs.Agent24.Infrastructure.Options;
using Microsoft.Extensions.Options;

namespace DvaLabs.Agent24.Infrastructure.Media;

/// <summary>
/// Jeton = base64url(charge) + "." + base64url(HMAC-SHA256(charge)), la charge étant « v1 \n tenant \n clé \n expiration ».
/// Le jeton est signé, pas chiffré : la clé n'a rien de secret (identifiants aléatoires). Ce qui compte : impossible de
/// le modifier, de le prolonger ou de l'appliquer à un autre fichier ou à un autre tenant sans le secret. Sans état : singleton.
/// </summary>
public sealed class MediaUrlSigner : IMediaUrlSigner
{
    private const string Version = "v1";
    private const int MaxTokenLength = 1024; // un jeton légitime fait environ 250 caractères

    private readonly byte[] _secret;
    private readonly int _defaultLifetimeSeconds;
    private readonly TimeProvider _time;

    public MediaUrlSigner(IOptions<MediaOptions> options, TimeProvider time)
    {
        var value = options.Value;
        if (!value.HasValidSecret)
            throw new InvalidOperationException(
                $"Media:UrlSecret est manquant ou trop court ({MediaOptions.UrlSecretMinLength} caractères minimum).");

        _secret = Encoding.UTF8.GetBytes(value.UrlSecret);
        _defaultLifetimeSeconds = value.UrlLifetimeSeconds;
        _time = time;
    }

    public string CreateToken(Guid tenantId, string key, TimeSpan? lifetime = null)
    {
        // Un tenant ne signe jamais la clé d'un autre : la vérification vaut aussi bien pour l'appelant que pour la lecture.
        if (!MediaKey.BelongsToTenant(key, tenantId))
            throw new ArgumentException("La clé n'appartient pas au tenant.", nameof(key));

        var life = lifetime ?? TimeSpan.FromSeconds(_defaultLifetimeSeconds);
        if (life <= TimeSpan.Zero || life > TimeSpan.FromSeconds(MediaOptions.MaxUrlLifetimeSeconds))
            throw new ArgumentOutOfRangeException(nameof(lifetime), "Durée de validité hors limites.");

        var expires = _time.GetUtcNow().Add(life).ToUnixTimeSeconds();
        var payload = Encoding.UTF8.GetBytes(
            string.Create(CultureInfo.InvariantCulture, $"{Version}\n{tenantId:N}\n{key}\n{expires}"));
        var mac = HMACSHA256.HashData(_secret, payload);
        return Base64Url.EncodeToString(payload) + "." + Base64Url.EncodeToString(mac);
    }

    public bool TryValidate(string? token, out MediaTokenClaims claims)
    {
        claims = default;
        if (string.IsNullOrEmpty(token) || token.Length > MaxTokenLength) return false;

        var dot = token.IndexOf('.');
        if (dot <= 0 || dot == token.Length - 1 || dot != token.LastIndexOf('.')) return false;

        byte[] payload;
        byte[] mac;
        try
        {
            payload = Base64Url.DecodeFromChars(token.AsSpan(0, dot));
            mac = Base64Url.DecodeFromChars(token.AsSpan(dot + 1));
        }
        catch (FormatException)
        {
            return false;
        }

        // Signature d'abord, en temps constant : la charge n'est lue qu'une fois authentifiée.
        var expected = HMACSHA256.HashData(_secret, payload);
        if (!CryptographicOperations.FixedTimeEquals(expected, mac)) return false;

        var fields = Encoding.UTF8.GetString(payload).Split('\n');
        if (fields.Length != 4 || fields[0] != Version) return false;
        if (!Guid.TryParseExact(fields[1], "N", out var tenantId)) return false;
        if (!long.TryParse(fields[3], NumberStyles.None, CultureInfo.InvariantCulture, out var expires)) return false;
        if (!MediaKey.BelongsToTenant(fields[2], tenantId)) return false;

        DateTimeOffset expiresAt;
        try
        {
            expiresAt = DateTimeOffset.FromUnixTimeSeconds(expires);
        }
        catch (ArgumentOutOfRangeException)
        {
            return false;
        }

        if (_time.GetUtcNow() >= expiresAt) return false;

        claims = new MediaTokenClaims(tenantId, fields[2], expiresAt);
        return true;
    }
}
