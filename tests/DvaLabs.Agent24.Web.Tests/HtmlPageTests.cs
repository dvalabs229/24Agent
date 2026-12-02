using DvaLabs.Agent24.Web.Tests.Support;

namespace DvaLabs.Agent24.Web.Tests;

/// <summary>Les utilitaires de lecture du HTML : une erreur ici fausserait tous les scénarios, autant la voir tout de suite.</summary>
public sealed class HtmlPageTests
{
    private const string Sample = """
        <html><head><title>Cr&#xE9;ation</title><script>var x = "<form>";</script></head><body>
        <h1>Cr&#xE9;ation du compte</h1>
        <p>Nous avons envoy&#xE9; &#xE0; <strong>awa@example.test</strong> un code. D&#x27;accord.</p>
        <!-- commentaire <form> -->
        <form method="post">
          <input type="hidden" name="_handler" value="register" />
          <input type="hidden" name="__RequestVerificationToken" value="tok&amp;en" />
          <input name="Input.Email" type="email" value="" />
          <input type="password" name="Input.Password" value="" />
          <input type="checkbox" name="accept_terms" value="true" />
          <input type="checkbox" name="newsletter" value="yes" checked />
          <input type="text" name="locked" value="x" disabled />
          <button type="submit" name="go" value="1">Valider</button>
        </form>
        <form method="post">
          <input type="hidden" name="_handler" value="resend">
          <input type="hidden" name="__RequestVerificationToken" value="tok2">
        </form>
        </body></html>
        """;

    [Fact]
    public void Forms_are_found_by_their_handler()
    {
        var page = HtmlPage.Parse(Sample);

        Assert.Equal(2, page.Forms.Count);
        Assert.Equal("register", page.Form("register").Handler);
        Assert.Equal("resend", page.Form("resend").Handler);
    }

    [Fact]
    public void An_unknown_handler_names_the_forms_that_exist()
    {
        var page = HtmlPage.Parse(Sample);

        var error = Assert.Throws<InvalidOperationException>(() => page.Form("login"));

        Assert.Contains("register", error.Message);
        Assert.Contains("resend", error.Message);
    }

    [Fact]
    public void The_antiforgery_token_is_read_and_decoded()
    {
        var page = HtmlPage.Parse(Sample);

        Assert.Equal("tok&en", page.Form("register").AntiforgeryToken);
        Assert.Equal("tok2", page.Form("resend").AntiforgeryToken);
        Assert.Equal("tok&en", page.AntiforgeryToken);
    }

    [Fact]
    public void A_page_without_a_form_has_no_token()
    {
        var page = HtmlPage.Parse("<p>Bonjour</p>");

        Assert.Empty(page.Forms);
        Assert.Null(page.AntiforgeryToken);
    }

    [Fact]
    public void Only_what_a_browser_would_send_is_collected()
    {
        var form = HtmlPage.Parse(Sample).Form("register");
        var names = form.Fields.Select(f => f.Key).ToList();

        Assert.Contains("Input.Email", names);
        Assert.Contains("Input.Password", names);
        Assert.DoesNotContain("accept_terms", names);   // case non cochée
        Assert.Contains("newsletter", names);           // case cochée
        Assert.DoesNotContain("locked", names);         // champ désactivé
        Assert.DoesNotContain("go", names);             // bouton
    }

    [Fact]
    public void A_field_is_set_by_full_name_or_last_segment_and_a_checkbox_is_checked_by_name()
    {
        var form = HtmlPage.Parse(Sample).Form("register");

        form.Set("Email", "awa@example.test").Set("Input.Password", "secret").Check("accept_terms");

        Assert.Equal("awa@example.test", form.Get("Input.Email"));
        Assert.Equal("secret", form.Get("Input.Password"));
        Assert.Equal("true", form.Get("accept_terms"));
    }

    [Fact]
    public void Setting_an_unknown_field_fails_instead_of_sending_an_empty_form()
    {
        var form = HtmlPage.Parse(Sample).Form("register");

        var error = Assert.Throws<InvalidOperationException>(() => form.Set("Telephone", "0102"));

        Assert.Contains("Input.Email", error.Message);
    }

    [Fact]
    public void Setting_an_ambiguous_field_fails()
    {
        var page = HtmlPage.Parse("""
            <form><input type="hidden" name="_handler" value="x" /><input name="A.Code" /><input name="B.Code" /></form>
            """);

        Assert.Throws<InvalidOperationException>(() => page.Form("x").Set("Code", "1"));
        // Le nom complet lève l'ambiguïté.
        page.Form("x").Set("A.Code", "1");
    }

    [Fact]
    public async Task The_form_content_carries_the_handler_and_the_token()
    {
        var form = HtmlPage.Parse(Sample).Form("register");
        form.Set("Email", "awa@example.test");

        var body = await form.ToContent().ReadAsStringAsync();

        Assert.Contains("_handler=register", body);
        Assert.Contains("__RequestVerificationToken=tok%26en", body);
        Assert.Contains("Input.Email=awa%40example.test", body);
    }

    [Fact]
    public void Text_is_decoded_without_markup_and_without_spurious_spaces_around_inline_tags()
    {
        var page = HtmlPage.Parse(Sample);

        Assert.True(page.ContainsText("Création du compte"));
        Assert.True(page.ContainsText("Nous avons envoyé à awa@example.test un code. D'accord."));
        // Scripts et commentaires ne sont pas du texte visible.
        Assert.DoesNotContain("var x", page.Text);
        Assert.DoesNotContain("commentaire", page.Text);
    }

    [Fact]
    public void ContainsText_ignores_differences_in_whitespace()
    {
        var page = HtmlPage.Parse("<p>Un   code\n   envoyé.</p>");

        Assert.True(page.ContainsText("Un code envoyé."));
        Assert.False(page.ContainsText("Un code reçu."));
    }

    [Fact]
    public void A_redirect_is_resolved_against_the_request_and_compared_by_path()
    {
        var request = new Uri("https://localhost/register");

        var relative = new PageResponse(System.Net.HttpStatusCode.Found, request, "/activate", "");
        var absolute = new PageResponse(System.Net.HttpStatusCode.Found, request, "https://localhost/activate", "");
        var foreign = new PageResponse(System.Net.HttpStatusCode.Found, request, "https://evil.example/activate", "");
        var notRedirect = new PageResponse(System.Net.HttpStatusCode.OK, request, null, "");

        Assert.True(relative.RedirectsTo("/activate"));
        Assert.True(absolute.RedirectsTo("/activate"));
        Assert.False(foreign.RedirectsTo("/activate"));
        Assert.False(relative.RedirectsTo("/login"));
        Assert.False(notRedirect.RedirectsTo("/activate"));
    }

    [Fact]
    public void The_test_clock_only_moves_when_told_to()
    {
        var start = new DateTimeOffset(2026, 12, 2, 10, 0, 0, TimeSpan.Zero);
        var clock = new TestClock(start);

        Assert.Equal(start, clock.GetUtcNow());
        clock.Advance(TimeSpan.FromSeconds(61));
        Assert.Equal(start.AddSeconds(61), clock.GetUtcNow());
    }

    [Fact]
    public async Task The_fake_sender_reads_the_activation_code_and_ignores_other_messages()
    {
        var sender = new FakeEmailSender();
        await sender.SendAsync(new DvaLabs.Agent24.Application.Abstractions.EmailMessage(
            "awa@example.test", "Réinitialisation", "<p/>", "Lien : https://app.test/reset-password?token=ab123456cd"));
        Assert.Null(sender.LastActivationCodeFor("awa@example.test"));

        await sender.SendAsync(new DvaLabs.Agent24.Application.Abstractions.EmailMessage(
            "Awa@Example.test", "Votre code d’activation 24Agent", "<p/>", "Bonjour,\n\n    482913\n\nCe code est valable 15 minutes."));

        Assert.Equal("482913", sender.LastActivationCodeFor("awa@example.test"));
        Assert.Null(sender.LastActivationCodeFor("autre@example.test"));
        Assert.Equal(2, sender.SentTo("AWA@example.test").Count);
    }
}
