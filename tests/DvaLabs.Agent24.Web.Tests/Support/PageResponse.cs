using System.Net;

namespace DvaLabs.Agent24.Web.Tests.Support;

/// <summary>Une réponse du serveur de test : statut, redirection éventuelle et page lue.</summary>
public sealed class PageResponse
{
    private HtmlPage? _page;

    public PageResponse(
        HttpStatusCode status,
        Uri requestUri,
        string? rawLocation,
        string body,
        IReadOnlyDictionary<string, string[]>? headers = null)
    {
        Status = status;
        RequestUri = requestUri;
        RawLocation = rawLocation;
        Body = body;
        Headers = new Dictionary<string, string[]>(headers ?? new Dictionary<string, string[]>(), StringComparer.OrdinalIgnoreCase);
        // Résolution à la manière d'un navigateur : l'en-tête Location peut être relatif.
        Location = rawLocation is not null && Uri.TryCreate(requestUri, rawLocation, out var location) ? location : null;
    }

    public HttpStatusCode Status { get; }

    /// <summary>Adresse demandée (celle d'un POST sert aussi d'adresse d'envoi pour le formulaire suivant).</summary>
    public Uri RequestUri { get; }

    /// <summary>En-tête Location tel que reçu (sert aux contrôles de redirection ouverte), ou null.</summary>
    public string? RawLocation { get; }

    /// <summary>Location résolue par rapport à la requête, ou null.</summary>
    public Uri? Location { get; }

    public string Body { get; }

    /// <summary>En-têtes de la réponse (ceux du contenu compris), noms insensibles à la casse.</summary>
    public IReadOnlyDictionary<string, string[]> Headers { get; }

    /// <summary>Première valeur de cet en-tête, ou null s'il est absent.</summary>
    public string? Header(string name) => Headers.TryGetValue(name, out var values) && values.Length > 0 ? values[0] : null;

    /// <summary>Lignes Set-Cookie brutes (elles contiennent des valeurs sensibles : à n'afficher dans aucun message).</summary>
    public IReadOnlyList<string> SetCookies => Headers.TryGetValue("Set-Cookie", out var values) ? values : Array.Empty<string>();

    /// <summary>Noms des cookies posés par cette réponse.</summary>
    public IReadOnlyList<string> CookieNames => SetCookies.Select(c => c.Split('=', 2)[0].Trim()).ToArray();

    /// <summary>
    /// Attributs (« secure », « httponly », « samesite=lax », « path=/ »…) du cookie posé sous ce nom, en minuscules,
    /// sans sa valeur ; null si la réponse ne le pose pas.
    /// </summary>
    public IReadOnlyList<string>? CookieAttributes(string name)
    {
        var line = SetCookies.FirstOrDefault(c => c.StartsWith(name + "=", StringComparison.Ordinal));
        return line?.Split(';').Skip(1).Select(a => a.Trim().ToLowerInvariant()).ToArray();
    }

    public bool IsRedirect => (int)Status is >= 300 and < 400 && Location is not null;

    public HtmlPage Page => _page ??= HtmlPage.Parse(Body);

    public string Text => Page.Text;

    public bool ContainsText(string expected) => Page.ContainsText(expected);

    /// <summary>Redirige vers ce chemin (avec sa requête éventuelle), sur le même site.</summary>
    public bool RedirectsTo(string pathAndQuery) =>
        IsRedirect
        && string.Equals(Location!.Host, RequestUri.Host, StringComparison.OrdinalIgnoreCase)
        && Location.PathAndQuery == pathAndQuery;

    /// <summary>Résumé pour les messages d'échec des assertions (jamais de jeton ni de code : seulement statut, adresses et texte).</summary>
    public override string ToString() =>
        $"{(int)Status} {RequestUri.PathAndQuery}" + (RawLocation is null ? "" : $" -> {RawLocation}") + $" | {Truncate(Text, 300)}";

    private static string Truncate(string value, int max) => value.Length <= max ? value : value[..max] + "…";
}
