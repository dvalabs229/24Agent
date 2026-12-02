using System.Net;
using System.Text.RegularExpressions;
using System.Web;
using DvaLabs.Agent24.Web.Components.Auth;

namespace DvaLabs.Agent24.Web.Tests.Support;

/// <summary>Un compte fictif à créer. Chaque scénario prend le sien : la base d'une fabrique est partagée entre ses tests.</summary>
public sealed record TestAccount(string FullName, string Company, string Email, string Password)
{
    /// <summary>Mot de passe conforme à la politique (lettre, chiffre, caractère spécial, hors liste de mots courants).</summary>
    public const string ValidPassword = "Lagune-Mangue-2026!";

    public static TestAccount New(string companyPrefix) => new(
        "Awa Test",
        $"{companyPrefix} {Guid.NewGuid().ToString("N")[..8]}",
        $"awa-{Guid.NewGuid():N}@example.test",
        ValidPassword);
}

/// <summary>Parcours de l'application réutilisés par les scénarios, chacun vérifiant ses propres étapes (échec explicite sinon).</summary>
public static class Journeys
{
    /// <summary>Remplit et envoie /register, vide l'outbox (le code part par e-mail) et rend la réponse du serveur (redirection vers /activate).</summary>
    public static async Task<PageResponse> RegisterAsync(Agent24WebFactory factory, TestBrowser browser, TestAccount account)
    {
        var form = await browser.GetAsync("/register");
        Assert.True(form.Status == HttpStatusCode.OK, $"GET /register : {form}");

        var posted = await browser.SubmitAsync(form, "register", f => f
            .Set("FullName", account.FullName)
            .Set("CompanyName", account.Company)
            .Set("Email", account.Email)
            .Set("Password", account.Password)
            .Check("accept_terms"));
        Assert.True(posted.RedirectsTo("/activate"), $"Inscription non aboutie : {posted}");

        await factory.FlushEmailsAsync();
        return posted;
    }

    /// <summary>Saisit sur /activate le code reçu par e-mail et rend la page d'arrivée (« / », session ouverte).</summary>
    public static async Task<PageResponse> ActivateAsync(Agent24WebFactory factory, TestBrowser browser, TestAccount account)
    {
        var code = factory.Emails.LastActivationCodeFor(account.Email)
            ?? throw new InvalidOperationException("Aucun e-mail d'activation reçu par ce compte.");

        var activatePage = await browser.GetAsync("/activate");
        Assert.True(activatePage.Status == HttpStatusCode.OK, $"GET /activate : {activatePage}");

        var posted = await browser.SubmitAsync(activatePage, "activate", f => f.Set("Code", code));
        Assert.True(posted.RedirectsTo("/"), $"Activation non aboutie : {posted}");

        return await browser.FollowAsync(posted);
    }

    /// <summary>Inscrit puis active un compte : le navigateur rendu est connecté.</summary>
    public static async Task<TestBrowser> SignedInAccountAsync(Agent24WebFactory factory, TestAccount account)
    {
        var browser = new TestBrowser(factory);
        await RegisterAsync(factory, browser, account);
        var home = await ActivateAsync(factory, browser, account);
        Assert.True(home.Status == HttpStatusCode.OK, $"Page d'accueil après activation : {home}");
        return browser;
    }

    /// <summary>Envoie /login (avec ?ReturnUrl=… si demandé) et rend la réponse brute du serveur.</summary>
    public static async Task<PageResponse> LoginAsync(TestBrowser browser, string email, string password, string? returnUrl = null)
    {
        var url = returnUrl is null ? "/login" : "/login?ReturnUrl=" + Uri.EscapeDataString(returnUrl);
        var form = await browser.GetAsync(url);
        Assert.True(form.Status == HttpStatusCode.OK, $"GET {url} : {form}");

        return await browser.SubmitAsync(form, "login", f => f.Set("Email", email).Set("Password", password));
    }

    /// <summary>Demande un lien sur /forgot-password, vide l'outbox et rend la réponse du serveur au POST (redirection vers « E-mail envoyé »).</summary>
    public static async Task<PageResponse> RequestResetAsync(Agent24WebFactory factory, TestBrowser browser, string email)
    {
        var form = await browser.GetAsync("/forgot-password");
        Assert.True(form.Status == HttpStatusCode.OK, $"GET /forgot-password : {form}");

        var posted = await browser.SubmitAsync(form, "forgot-password", f => f.Set("Email", email));
        await factory.FlushEmailsAsync();
        return posted;
    }

    /// <summary>Chemin et requête (« /reset-password?uid=…&token=… ») du lien reçu par cette adresse.</summary>
    public static string ResetLinkFor(Agent24WebFactory factory, string email) =>
        (factory.Emails.LastResetLinkFor(email) ?? throw new InvalidOperationException("Aucun lien de réinitialisation reçu par cette adresse.")).PathAndQuery;

    public static string UidOf(string linkPathAndQuery) => QueryValue(linkPathAndQuery, "uid");

    public static string TokenOf(string linkPathAndQuery) => QueryValue(linkPathAndQuery, "token");

    /// <summary>Ouvre le lien et envoie le formulaire « nouveau mot de passe » ; rend la réponse au POST.</summary>
    public static async Task<PageResponse> ResetPasswordAsync(TestBrowser browser, string linkPathAndQuery, string newPassword)
    {
        var form = await browser.GetAsync(linkPathAndQuery);
        Assert.True(form.Status == HttpStatusCode.OK, $"GET du lien : {form}");

        return await browser.SubmitAsync(form, "reset-password", f => f.Set("Password", newPassword).Set("Confirmation", newPassword));
    }

    /// <summary>
    /// Le jeton du lien n'est jamais réécrit dans la page, ni tel quel, ni encodé pour une URL, ni pour du HTML.
    /// Seule exception : l'attribut « action » d'un formulaire qui vaut exactement l'adresse de la page (celle que le
    /// navigateur affiche déjà, et où il enverrait le formulaire sans cet attribut : le serveur relit le jeton dans la requête).
    /// Tout autre emplacement (champ caché, texte, lien) reste refusé.
    /// </summary>
    public static void AssertTokenNotEchoed(string linkPathAndQuery, PageResponse page)
    {
        var token = TokenOf(linkPathAndQuery);
        var body = SelfActionAttribute.Replace(page.Body, match =>
        {
            var action = WebUtility.HtmlDecode(match.Groups["value"].Value);
            return action == linkPathAndQuery || action == page.RequestUri.PathAndQuery ? "" : match.Value;
        });

        foreach (var form in new[] { token, Uri.EscapeDataString(token), WebUtility.HtmlEncode(token) })
        {
            var at = body.IndexOf(form, StringComparison.Ordinal);
            if (at >= 0)
            {
                // Le message montre le HTML juste AVANT le jeton (jamais le jeton lui-même) : on voit quel élément le réécrit.
                var before = body[Math.Max(0, at - 200)..at];
                Assert.Fail($"Jeton réécrit dans la page. HTML juste avant : …{before}");
            }
        }
    }

    private static readonly Regex SelfActionAttribute = new(@"\saction=""(?<value>[^""]*)""", RegexOptions.CultureInvariant);

    private static string QueryValue(string pathAndQuery, string name) =>
        HttpUtility.ParseQueryString(new Uri("https://localhost" + pathAndQuery).Query)[name]
        ?? throw new InvalidOperationException($"Paramètre « {name} » absent du lien.");

    /// <summary>Un code à 6 chiffres qui n'est pas <paramref name="realCode"/> : un « code faux » certain, sans tirage au sort.</summary>
    public static string WrongCodeFor(string realCode) => realCode == "123456" ? "654321" : "123456";
}
