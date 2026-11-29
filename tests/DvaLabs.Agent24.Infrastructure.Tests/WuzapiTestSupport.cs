using System.Net;
using System.Text;
using DvaLabs.Agent24.Infrastructure.Wuzapi;
using Microsoft.Extensions.Options;
using MsOptions = Microsoft.Extensions.Options.Options;

namespace DvaLabs.Agent24.Infrastructure.Tests;

/// <summary>Outillage commun des tests Wuzapi : options, clés, faux serveur HTTP.</summary>
internal static class WuzapiTestSupport
{
    public const string AdminToken = "admin-test-token";
    public const string Secret = "test-instance-secret-0123456789abcdef";

    public static IOptions<WuzapiOptions> Options(Action<WuzapiOptions>? configure = null)
    {
        var options = new WuzapiOptions
        {
            AdminToken = AdminToken,
            InstanceSecret = Secret,
            WebhookBaseUrl = "http://app.test:5080",
            TypingDelayBaseMs = 0,
            TypingDelayPerCharMs = 0,
            TypingDelayMaxMs = 0,
            PairingRetryDelayMs = 0,
        };
        configure?.Invoke(options);
        return MsOptions.Create(options);
    }

    public static WuzapiClient Client(FakeWuzapiHandler handler, IOptions<WuzapiOptions> options) =>
        new(new HttpClient(handler) { BaseAddress = new Uri("http://wuzapi.test/") }, options);

    public static string Ok(string dataJson = "{}") => $$"""{"code":200,"data":{{dataJson}},"success":true}""";

    /// <summary>Réponse réelle de /session/hmac/config : 200 sans enveloppe { code, success, data } (constaté en test réel).</summary>
    public const string HmacSavedBody = "{\"Details\":\"HMAC configuration saved successfully\"}";

    public static string Error(int code, string message) => $$"""{"code":{{code}},"error":"{{message}}","success":false}""";
}

public sealed record RecordedRequest(string Method, string Path, string Body, string? UserToken, string? Authorization);

/// <summary>Faux Wuzapi : réponses programmées par « METHODE /chemin », toutes les requêtes sont enregistrées.</summary>
internal sealed class FakeWuzapiHandler : HttpMessageHandler
{
    private readonly Dictionary<string, (HttpStatusCode Status, string Body)> _routes = new();
    private readonly Dictionary<string, Queue<(HttpStatusCode Status, string Body)>> _sequences = new();

    public List<RecordedRequest> Requests { get; } = [];
    public bool Unreachable { get; set; }

    public FakeWuzapiHandler On(string route, HttpStatusCode status, string body)
    {
        _routes[route] = (status, body);
        return this;
    }

    /// <summary>Réponses successives pour une route (la première requête reçoit la première, etc.) ; ensuite, la route normale.</summary>
    public FakeWuzapiHandler OnSequence(string route, params (HttpStatusCode Status, string Body)[] responses)
    {
        _sequences[route] = new Queue<(HttpStatusCode Status, string Body)>(responses);
        return this;
    }

    public bool Called(string route) => Requests.Any(r => $"{r.Method} {r.Path}" == route);

    // NonValidated : la valeur brute, sans interprétation (« Authorization » sans schéma n'est pas un format standard).
    private static string? RawHeader(HttpRequestMessage request, string name)
    {
        foreach (var header in request.Headers.NonValidated)
        {
            if (string.Equals(header.Key, name, StringComparison.OrdinalIgnoreCase))
                return header.Value.ToString();
        }
        return null;
    }

    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        if (Unreachable) throw new HttpRequestException("connexion refusée");

        var body = request.Content is null ? string.Empty : await request.Content.ReadAsStringAsync(cancellationToken);
        Requests.Add(new RecordedRequest(request.Method.Method, request.RequestUri!.AbsolutePath, body,
            RawHeader(request, "token"), RawHeader(request, "Authorization")));

        var key = $"{request.Method.Method} {request.RequestUri.AbsolutePath}";
        var (status, content) = _sequences.TryGetValue(key, out var queue) && queue.Count > 0
            ? queue.Dequeue()
            : _routes.TryGetValue(key, out var route)
                ? route
                : (HttpStatusCode.NotFound, WuzapiTestSupport.Error(404, "not found"));

        return new HttpResponseMessage(status) { Content = new StringContent(content, Encoding.UTF8, "application/json") };
    }
}

/// <summary>Horloge pilotable à la main.</summary>
internal sealed class ManualTimeProvider(DateTimeOffset start) : TimeProvider
{
    private DateTimeOffset _now = start;
    public override DateTimeOffset GetUtcNow() => _now;
    public void Advance(TimeSpan by) => _now += by;
}
