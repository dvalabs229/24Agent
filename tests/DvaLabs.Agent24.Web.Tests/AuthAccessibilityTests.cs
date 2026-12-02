using System.Text.RegularExpressions;
using DvaLabs.Agent24.Application.Abstractions;
using DvaLabs.Agent24.Web.Components.Auth;
using DvaLabs.Agent24.Web.Tests.Support;

namespace DvaLabs.Agent24.Web.Tests;

/// <summary>
/// Accessibilité et rendu sans JavaScript des écrans d'authentification (A5.2). Le serveur ne rend que du HTML : ces contrôles
/// portent sur ce HTML et sur les feuilles livrées, pas sur un navigateur.
/// </summary>
public sealed class AuthAccessibilityTests(Agent24WebFactory factory) : IClassFixture<Agent24WebFactory>
{
    private static readonly Regex AlertTag = new("""<div[^>]*class="auth-alert"[^>]*>""", RegexOptions.CultureInvariant);

    [Fact]
    public async Task A_login_error_is_an_alert_that_takes_focus_without_a_contradicting_live_region()
    {
        using var browser = new TestBrowser(factory);

        var page = await Journeys.LoginAsync(browser, $"inconnu-{Guid.NewGuid():N}@example.test", "Mot-de-passe-1");

        var alert = AlertTag.Match(page.Body);
        Assert.True(alert.Success, page.ToString());
        Assert.Contains("role=\"alert\"", alert.Value);
        Assert.Contains("tabindex=\"-1\"", alert.Value);
        Assert.Contains("autofocus", alert.Value);
        Assert.DoesNotContain("aria-live", alert.Value);
    }

    [Fact]
    public async Task A_field_error_marks_the_field_invalid_links_its_message_and_takes_focus()
    {
        using var browser = new TestBrowser(factory);
        var form = await browser.GetAsync("/forgot-password");

        var page = await browser.SubmitAsync(form, "forgot-password", f => f.Set("Email", ""));

        var input = Regex.Match(page.Body, """<input[^>]*id="auth-email"[^>]*>""");
        Assert.True(input.Success, page.ToString());
        Assert.Contains("aria-invalid=\"true\"", input.Value);
        Assert.Contains("aria-describedby=\"auth-email-error\"", input.Value);
        Assert.Contains("autofocus", input.Value);
        Assert.Contains("id=\"auth-email-error\"", page.Body);
    }

    [Fact]
    public async Task A_field_without_error_does_not_take_focus()
    {
        using var browser = new TestBrowser(factory);

        var page = await browser.GetAsync("/forgot-password");

        var input = Regex.Match(page.Body, """<input[^>]*id="auth-email"[^>]*>""");
        Assert.True(input.Success, page.ToString());
        Assert.DoesNotContain("autofocus", input.Value);
        Assert.DoesNotContain("aria-describedby", input.Value);
    }

    [Fact]
    public async Task The_password_toggle_has_a_fixed_label_and_a_pressed_state()
    {
        using var browser = new TestBrowser(factory);

        var page = await browser.GetAsync("/login");

        var toggle = Regex.Match(page.Body, """<button[^>]*data-auth-toggle-password[^>]*>""");
        Assert.True(toggle.Success, page.ToString());
        Assert.Contains($"aria-label=\"{AuthMessages.PasswordToggle}\"", toggle.Value);
        Assert.Contains("aria-pressed=\"false\"", toggle.Value);
        Assert.DoesNotContain("data-label-", toggle.Value); // le libellé ne change plus : seul l'état bascule
    }

    [Theory]
    [InlineData("/login")]
    [InlineData("/register")]
    [InlineData("/forgot-password")]
    [InlineData("/terms")]
    [InlineData("/privacy")]
    public async Task Each_public_auth_page_has_one_h1_a_labelled_main_and_a_language(string path)
    {
        using var browser = new TestBrowser(factory);

        var page = await browser.GetAsync(path);

        Assert.Single(Regex.Matches(page.Body, "<h1[ >]"));
        Assert.Contains("<main", page.Body);
        Assert.Contains("lang=\"fr\"", page.Body);
        Assert.Matches("<title>[^<]+- 24Agent</title>", page.Body);
    }

    [Fact]
    public async Task Every_text_input_has_a_label_bound_by_id()
    {
        using var browser = new TestBrowser(factory);

        foreach (var path in new[] { "/login", "/register", "/forgot-password" })
        {
            var page = await browser.GetAsync(path);
            var ids = Regex.Matches(page.Body, """<input(?![^>]*type="(?:hidden|checkbox)")[^>]*\sid="([^"]+)"[^>]*>""")
                .Select(m => m.Groups[1].Value).ToList();

            Assert.NotEmpty(ids);
            foreach (var id in ids)
                Assert.True(page.Body.Contains($"for=\"{id}\""), $"{path} : aucun libellé pour #{id}");
        }
    }

    [Fact]
    public void The_email_already_used_text_has_a_single_wording()
    {
        Assert.Equal(RegistrationResult.EmailAlreadyUsedMessage, AuthMessages.EmailAlreadyUsed);
    }

    [Fact]
    public void Programmatic_focus_targets_have_no_outline_frame()
    {
        // Régression : après navigation, Blazor focalise le <h1> (tabindex=-1) ; la règle :focus-visible du layout le cadrait en noir.
        var css = ReadWebFile("wwwroot/css/auth.css");

        var rule = Regex.Match(css, """\[tabindex="-1"\]:focus[^{]*\{[^}]*outline:\s*none""", RegexOptions.Singleline);
        Assert.True(rule.Success, "auth.css doit retirer le cadre des éléments tabindex=-1.");
    }

    [Fact]
    public void Motion_is_disabled_when_the_user_asks_for_reduced_motion()
    {
        var css = ReadWebFile("wwwroot/css/auth.css");

        var block = Regex.Match(css, """@media \(prefers-reduced-motion: reduce\)\s*\{(?<body>.*?)\n\}""", RegexOptions.Singleline);
        Assert.True(block.Success);
        Assert.Contains("animation: none", block.Groups["body"].Value);
        Assert.Contains("transition: none", block.Groups["body"].Value);
    }

    [Fact]
    public void What_needs_javascript_is_hidden_without_it()
    {
        var css = ReadWebFile("wwwroot/css/auth.css");

        var noScript = string.Join("\n", Regex.Matches(css, """@media \(scripting: none\)\s*\{(?<body>.*?)\n\}""", RegexOptions.Singleline)
            .Select(m => m.Groups["body"].Value));
        Assert.Contains(".auth-field__toggle", noScript);   // œil : n'agirait sur rien
        Assert.Contains(".auth-linkbtn__timer", noScript);  // décompte : tenu par auth.js
    }

    [Fact]
    public void The_script_adds_no_text_of_its_own_to_the_password_toggle()
    {
        var js = ReadWebFile("wwwroot/auth.js");

        Assert.DoesNotContain("data-label-hide", js);
        Assert.DoesNotContain("data-label-show", js);
    }

    /// <summary>Lit un fichier du projet Web en remontant jusqu'à la racine de la solution.</summary>
    private static string ReadWebFile(string relativePath)
    {
        for (var dir = new DirectoryInfo(AppContext.BaseDirectory); dir is not null; dir = dir.Parent)
        {
            if (!File.Exists(Path.Combine(dir.FullName, "DvaLabs.Agent24.slnx"))) continue;
            return File.ReadAllText(Path.Combine(dir.FullName, "src", "DvaLabs.Agent24.Web", relativePath));
        }

        throw new InvalidOperationException("Racine de la solution introuvable (DvaLabs.Agent24.slnx).");
    }
}
