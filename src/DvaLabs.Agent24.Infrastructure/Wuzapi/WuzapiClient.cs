using System.Net;
using System.Text;
using System.Text.Json;
using Microsoft.Extensions.Options;

namespace DvaLabs.Agent24.Infrastructure.Wuzapi;

public sealed class WuzapiException(HttpStatusCode statusCode, string message) : Exception(message)
{
    public HttpStatusCode StatusCode { get; } = statusCode;
}

/// <summary>Réponse Wuzapi. Enveloppe habituelle : { code, success, data, error } ; certaines routes répondent sans enveloppe.</summary>
public sealed record WuzapiResponse(HttpStatusCode StatusCode, bool Success, JsonElement? Data, string? Error)
{
    public static WuzapiResponse Parse(HttpStatusCode status, string body)
    {
        try
        {
            using var doc = JsonDocument.Parse(body);
            JsonElement? root = doc.RootElement.Clone();
            var data = root.Prop("data");
            var error = root.Str("error");
            // Toutes les routes Wuzapi n'utilisent pas la même enveloppe : certaines (ex. /session/hmac/config) répondent
            // 200 avec { "Details": "..." } sans champ « success ». Succès = statut 2xx et pas de « success: false » explicite.
            var explicitFailure = root.Prop("success") is JsonElement s && s.ValueKind == JsonValueKind.False;
            return new WuzapiResponse(status, (int)status < 300 && !explicitFailure, data, error);
        }
        catch (JsonException)
        {
            var text = body.Length > 200 ? body[..200] : body;
            return new WuzapiResponse(status, (int)status < 300, null, string.IsNullOrWhiteSpace(text) ? null : text);
        }
    }

    public WuzapiResponse EnsureSuccess()
    {
        if (!Success)
            throw new WuzapiException(StatusCode, Error ?? $"Wuzapi a répondu {(int)StatusCode}.");
        return this;
    }
}

public sealed record WuzapiSessionStatus(bool Connected, bool LoggedIn);

/// <summary>
/// Client HTTP de Wuzapi (endpoints vérifiés dans API.md et handlers.go du dépôt Wuzapi).
/// Authentification : header « token » pour une instance, « Authorization » pour l'administration.
/// </summary>
public sealed class WuzapiClient(HttpClient http, IOptions<WuzapiOptions> options)
{
    private static readonly JsonSerializerOptions JsonOptions = new();

    // ---- Administration ----

    public async Task CreateUserAsync(string name, string token, string webhookUrl, string events, string hmacKey, CancellationToken ct)
    {
        var body = new { name, token, webhook = webhookUrl, events, hmacKey };
        (await SendAsync(HttpMethod.Post, "/admin/users", null, body, ct, admin: true)).EnsureSuccess();
    }

    // ---- Session ----

    /// <summary>Null si l'instance n'existe pas (token inconnu → 401).</summary>
    public async Task<WuzapiSessionStatus?> GetSessionStatusAsync(string token, CancellationToken ct)
    {
        var response = await SendAsync(HttpMethod.Get, "/session/status", token, null, ct);
        if (response.StatusCode == HttpStatusCode.Unauthorized) return null;
        response.EnsureSuccess();
        return new WuzapiSessionStatus(response.Data.Flag("connected"), response.Data.Flag("loggedIn"));
    }

    /// <summary>Data-URI du QR code, ou null s'il n'est pas disponible (pas encore généré, déjà connecté…).</summary>
    public async Task<string?> GetQrCodeAsync(string token, CancellationToken ct)
    {
        var response = await SendAsync(HttpMethod.Get, "/session/qr", token, null, ct);
        if (!response.Success) return null;
        var qr = response.Data.Str("QRCode");
        return qr is not null && qr.StartsWith("data:image/", StringComparison.Ordinal) ? qr : null;
    }

    public async Task ConnectAsync(string token, IReadOnlyList<string> events, CancellationToken ct)
    {
        var response = await SendAsync(HttpMethod.Post, "/session/connect", token, new { Subscribe = events, Immediate = true }, ct);
        if (response.StatusCode == HttpStatusCode.Conflict) return; // déjà connecté
        response.EnsureSuccess();
    }

    /// <summary>Code de jumelage pour lier le numéro sans scanner de QR code. <paramref name="phone"/> : chiffres uniquement, avec l'indicatif du pays.</summary>
    public async Task<string> PairPhoneAsync(string token, string phone, CancellationToken ct)
    {
        var response = (await SendAsync(HttpMethod.Post, "/session/pairphone", token, new { Phone = phone }, ct)).EnsureSuccess();
        return response.Data.Str("LinkingCode")
            ?? throw new WuzapiException(response.StatusCode, "Wuzapi n'a pas renvoyé de code de jumelage.");
    }

    public async Task DisconnectAsync(string token, CancellationToken ct) =>
        (await SendAsync(HttpMethod.Post, "/session/disconnect", token, null, ct)).EnsureSuccess();

    public async Task LogoutAsync(string token, CancellationToken ct) =>
        (await SendAsync(HttpMethod.Post, "/session/logout", token, null, ct)).EnsureSuccess();

    public async Task SetWebhookAsync(string token, string webhookUrl, IReadOnlyList<string> events, CancellationToken ct) =>
        (await SendAsync(HttpMethod.Post, "/webhook", token, new { webhookurl = webhookUrl, events }, ct)).EnsureSuccess();

    public async Task SetHmacKeyAsync(string token, string hmacKey, CancellationToken ct) =>
        (await SendAsync(HttpMethod.Post, "/session/hmac/config", token, new { hmac_key = hmacKey }, ct)).EnsureSuccess();

    // ---- Messages ----

    /// <summary>Envoie un texte. <paramref name="phone"/> : de préférence le JID complet du chat (… @s.whatsapp.net ou @lid).</summary>
    public async Task<string?> SendTextAsync(string token, string phone, string text, CancellationToken ct)
    {
        var response = (await SendAsync(HttpMethod.Post, "/chat/send/text", token, new { Phone = phone, Body = text }, ct)).EnsureSuccess();
        return response.Data.Str("Id");
    }

    /// <summary>Indicateur « en train d'écrire » ; best effort, un échec n'est pas bloquant.</summary>
    public async Task<bool> SetPresenceAsync(string token, string phone, string state, CancellationToken ct)
    {
        var response = await SendAsync(HttpMethod.Post, "/chat/presence", token, new { Phone = phone, State = state }, ct);
        return response.Success;
    }

    private async Task<WuzapiResponse> SendAsync(HttpMethod method, string path, string? userToken, object? body,
        CancellationToken ct, bool admin = false)
    {
        using var request = new HttpRequestMessage(method, path);
        if (admin)
            request.Headers.TryAddWithoutValidation("Authorization", options.Value.AdminToken);
        else if (userToken is not null)
            request.Headers.TryAddWithoutValidation("token", userToken);

        // Wuzapi exige un corps JSON sur POST (même vide) : /session/connect répond 400 sinon.
        if (method == HttpMethod.Post)
            request.Content = new StringContent(JsonSerializer.Serialize(body ?? new { }, JsonOptions), Encoding.UTF8, "application/json");

        using var response = await http.SendAsync(request, ct);
        var text = await response.Content.ReadAsStringAsync(ct);
        return WuzapiResponse.Parse(response.StatusCode, text);
    }
}
