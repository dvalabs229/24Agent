using Microsoft.AspNetCore.Mvc.Testing;

namespace DvaLabs.Agent24.Web.Tests.Support;

/// <summary>
/// Un « navigateur » : un client HTTP avec son propre jeu de cookies (session, parcours d'activation, jeton anti-contrefaçon).
/// Les redirections ne sont pas suivies automatiquement : un scénario voit chaque étape (302, cookies posés) et choisit de la suivre.
/// Deux navigateurs d'une même fabrique sont deux visiteurs distincts devant la même application.
/// </summary>
public sealed class TestBrowser : IDisposable
{
    private readonly HttpClient _http;

    /// <param name="baseAddress">https://localhost par défaut. Une adresse http sert aux scénarios « cookie Secure même en clair ».</param>
    public TestBrowser(WebApplicationFactory<Program> factory, Uri? baseAddress = null)
    {
        _http = factory.CreateClient(new WebApplicationFactoryClientOptions
        {
            // https : le cookie de connexion est Secure hors Development, un client http ne le renverrait jamais.
            BaseAddress = baseAddress ?? new Uri("https://localhost"),
            AllowAutoRedirect = false,
            HandleCookies = true,
        });
    }

    public Task<PageResponse> GetAsync(string url, CancellationToken ct = default) =>
        GetAsync(new Uri(_http.BaseAddress!, url), ct);

    public async Task<PageResponse> GetAsync(Uri url, CancellationToken ct = default)
    {
        using var response = await _http.GetAsync(url, ct);
        return await ReadAsync(response, ct);
    }

    /// <summary>
    /// Envoie un formulaire de la page tel qu'un navigateur le ferait : champs cachés (_handler, jeton anti-contrefaçon)
    /// puis saisies de <paramref name="fill"/>, vers l'adresse de la page (requête comprise : ?ReturnUrl=…).
    /// </summary>
    public async Task<PageResponse> SubmitAsync(PageResponse page, string handler, Action<HtmlForm>? fill = null, CancellationToken ct = default)
    {
        var form = page.Page.Form(handler);
        fill?.Invoke(form);

        var target = form.Action is { Length: > 0 } action ? new Uri(page.RequestUri, action) : page.RequestUri;
        using var request = new HttpRequestMessage(HttpMethod.Post, target) { Content = form.ToContent() };
        using var response = await _http.SendAsync(request, ct);
        return await ReadAsync(response, ct);
    }

    /// <summary>Suit les redirections (GET) jusqu'à une page qui n'en est pas une.</summary>
    public async Task<PageResponse> FollowAsync(PageResponse response, int maxRedirects = 5, CancellationToken ct = default)
    {
        var current = response;
        for (var hops = 0; current.IsRedirect; hops++)
        {
            if (hops >= maxRedirects)
                throw new InvalidOperationException($"Plus de {maxRedirects} redirections : {current}");

            current = await GetAsync(current.Location!, ct);
        }

        return current;
    }

    public void Dispose() => _http.Dispose();

    private static async Task<PageResponse> ReadAsync(HttpResponseMessage response, CancellationToken ct)
    {
        // En-tête brut : « /\hôte » ou « //hôte » ne doivent pas être « corrigés » par l'analyse typée du client.
        string? rawLocation = null;
        foreach (var header in response.Headers.NonValidated)
        {
            if (string.Equals(header.Key, "Location", StringComparison.OrdinalIgnoreCase))
            {
                rawLocation = header.Value.ToString();
                break;
            }
        }
        var body = await response.Content.ReadAsStringAsync(ct);

        var headers = new Dictionary<string, string[]>(StringComparer.OrdinalIgnoreCase);
        foreach (var header in response.Headers)
            headers[header.Key] = header.Value.ToArray();
        foreach (var header in response.Content.Headers)
            headers[header.Key] = header.Value.ToArray();

        return new PageResponse(response.StatusCode, response.RequestMessage!.RequestUri!, rawLocation, body, headers);
    }
}
