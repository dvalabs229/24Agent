using System.Text.RegularExpressions;
using DvaLabs.Agent24.Web.Tests.Support;

namespace DvaLabs.Agent24.Web.Tests;

/// <summary>
/// Hygiène des journaux (règle du projet : aucun code, jeton ni mot de passe). Un parcours complet et sensible est joué, puis
/// tout ce que l'application a journalisé est relu. Les niveaux sont ceux d'appsettings.json : on contrôle ce que la
/// production écrirait avec la configuration livrée (monter le niveau d'un journal à la main reste de la responsabilité de l'exploitant).
/// Les messages d'échec n'indiquent que la nature de la fuite, la catégorie et le niveau, jamais la valeur.
/// </summary>
public sealed class LogHygieneTests
{
    private const string NewPassword = "Baobab-Fleuve-2027!";

    private sealed record Flow(IReadOnlyList<string> Codes, IReadOnlyList<(string Label, string Value)> Secrets, IReadOnlyList<string> Addresses);

    [Fact]
    public async Task No_code_token_password_or_secret_reaches_the_logs()
    {
        using var factory = new Agent24WebFactory();
        var flow = await PlayAsync(factory);

        var entries = factory.Logs;
        Assert.NotEmpty(entries); // la capture fonctionne : sans entrée, le contrôle ci-dessous ne prouverait rien

        foreach (var entry in entries)
        {
            foreach (var code in flow.Codes)
            {
                // Bornes de chiffres : six chiffres au milieu d'un nombre plus long n'est pas le code.
                Assert.False(
                    Regex.IsMatch(entry.Message, $@"(?<!\d){Regex.Escape(code)}(?!\d)"),
                    $"Un code d'activation figure dans un journal ({entry.Category}, {entry.Level}).");
            }

            foreach (var (label, value) in flow.Secrets)
            {
                Assert.False(
                    entry.Message.Contains(value, StringComparison.Ordinal),
                    $"{label} figure dans un journal ({entry.Category}, {entry.Level}).");
            }
        }
    }

    [Fact]
    public async Task No_email_address_reaches_the_logs()
    {
        using var factory = new Agent24WebFactory();
        var flow = await PlayAsync(factory);

        foreach (var entry in factory.Logs)
        {
            foreach (var address in flow.Addresses)
            {
                Assert.False(
                    entry.Message.Contains(address, StringComparison.OrdinalIgnoreCase),
                    $"Une adresse e-mail figure dans un journal ({entry.Category}, {entry.Level}).");
            }
        }
    }

    /// <summary>
    /// Inscription, code faux puis exact, renvoi de code, mot de passe oublié (lien ouvert, mot de passe refusé puis accepté),
    /// connexion avec l'ancien mot de passe, lien invalide : toutes les routes où un secret passe dans une requête ou un e-mail.
    /// </summary>
    private static async Task<Flow> PlayAsync(Agent24WebFactory factory)
    {
        var codes = new List<string>();

        // Compte A : inscription, un code faux, puis le bon.
        var a = TestAccount.New("Boutique Journal");
        using var browserA = new TestBrowser(factory);
        var registered = await Journeys.RegisterAsync(factory, browserA, a);
        var activatePage = await browserA.FollowAsync(registered);
        var codeA = factory.Emails.LastActivationCodeFor(a.Email)!;
        codes.Add(codeA);
        await browserA.SubmitAsync(activatePage, "activate", f => f.Set("Code", Journeys.WrongCodeFor(codeA)));
        await Journeys.ActivateAsync(factory, browserA, a);

        // Compte B : inscription puis renvoi du code après le délai.
        var b = TestAccount.New("Atelier Journal");
        using var browserB = new TestBrowser(factory);
        await Journeys.RegisterAsync(factory, browserB, b);
        codes.Add(factory.Emails.LastActivationCodeFor(b.Email)!);
        factory.Clock.Advance(TimeSpan.FromSeconds(61));
        var pageB = await browserB.GetAsync("/activate");
        await browserB.SubmitAsync(pageB, "resend");
        await factory.FlushEmailsAsync();
        codes.Add(factory.Emails.LastActivationCodeFor(b.Email)!);

        // Mot de passe oublié sur A.
        using var reset = new TestBrowser(factory);
        await Journeys.RequestResetAsync(factory, reset, a.Email);
        var link = Journeys.ResetLinkFor(factory, a.Email);
        var token = Journeys.TokenOf(link);
        var form = await reset.GetAsync(link);
        var weak = await reset.SubmitAsync(form, "reset-password", f => f.Set("Password", "abc").Set("Confirmation", "abc"));
        await reset.SubmitAsync(weak, "reset-password", f => f.Set("Password", NewPassword).Set("Confirmation", NewPassword));
        await Journeys.LoginAsync(reset, a.Email, a.Password);

        // Lien déjà utilisé et lien inventé : le jeton voyage dans l'adresse de la requête.
        await reset.GetAsync(link);
        var invented = "jeton-invente-" + Guid.NewGuid().ToString("N");
        await reset.GetAsync($"/reset-password?uid={Journeys.UidOf(link)}&token={invented}");
        await factory.FlushEmailsAsync();

        var secrets = new List<(string Label, string Value)>
        {
            ("Le jeton de réinitialisation", token),
            ("Le jeton de réinitialisation (encodé)", Uri.EscapeDataString(token)),
            ("Un jeton de lien", invented),
            ("Le lien de réinitialisation complet", factory.Emails.LastResetLinkFor(a.Email)!.AbsoluteUri),
            ("Un mot de passe", a.Password),
            ("Un mot de passe", b.Password),
            ("Un mot de passe", NewPassword),
            ("Le secret des codes", Agent24WebFactory.CodePepper),
        };

        return new Flow(codes, secrets, [a.Email, b.Email]);
    }
}
