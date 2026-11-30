using DvaLabs.Agent24.Application.Abstractions;
using DvaLabs.Agent24.Infrastructure.Mailing;
using DvaLabs.Agent24.Infrastructure.Options;
using MsOptions = Microsoft.Extensions.Options.Options;

namespace DvaLabs.Agent24.Infrastructure.Tests;

public class EmailTemplatesTests
{
    private const string LogoUrl = "https://app.example.com/brand/email/24agent-logo-email_3x.png";
    private const string ResetLink = "https://app.example.com/reset-password?token=abc-123_XYZ&email=awa%40example.com";
    private const string Code = "482913";

    private static EmailTemplates New(string? logoUrl = LogoUrl) =>
        new(MsOptions.Create(new EmailOptions { LogoUrl = logoUrl ?? string.Empty }));

    private static int Count(string text, string value)
    {
        var count = 0;
        for (var i = text.IndexOf(value, StringComparison.Ordinal); i >= 0; i = text.IndexOf(value, i + value.Length, StringComparison.Ordinal))
            count++;
        return count;
    }

    private static IEnumerable<EmailMessage> AllTemplates(EmailTemplates templates) =>
    [
        templates.ActivationCode("awa@example.com", Code, 15),
        templates.PasswordResetLink("awa@example.com", ResetLink, 30),
        templates.PasswordChanged("awa@example.com"),
    ];

    // --- Code d'activation ---

    [Fact]
    public void The_activation_email_contains_the_code_in_both_versions()
    {
        var mail = New().ActivationCode("awa@example.com", Code, 15);

        Assert.Contains(Code, mail.HtmlBody);
        Assert.Contains(Code, mail.TextBody);
    }

    [Fact]
    public void The_code_appears_only_once_and_never_in_the_subject_or_the_preview()
    {
        var mail = New().ActivationCode("awa@example.com", Code, 15);

        // Une seule occurrence par version : ni dans l'objet, ni dans le texte d'aperçu caché.
        Assert.Equal(1, Count(mail.HtmlBody, Code));
        Assert.Equal(1, Count(mail.TextBody, Code));
        Assert.DoesNotContain(Code, mail.Subject);
    }

    [Fact]
    public void The_activation_email_states_how_long_the_code_is_valid()
    {
        var mail = New().ActivationCode("awa@example.com", Code, 15);

        Assert.Contains("15 minutes", mail.HtmlBody);
        Assert.Contains("15 minutes", mail.TextBody);
        Assert.Contains("1 minute", New().ActivationCode("awa@example.com", Code, 1).TextBody);
    }

    [Fact]
    public void The_activation_email_is_addressed_to_the_recipient_with_a_french_subject()
    {
        var mail = New().ActivationCode("awa@example.com", Code, 15);

        Assert.Equal("awa@example.com", mail.To);
        Assert.Equal("Votre code d’activation 24Agent", mail.Subject);
    }

    [Fact]
    public void A_code_is_escaped_in_the_html_version()
    {
        var mail = New().ActivationCode("awa@example.com", "<b>1</b>", 15);

        Assert.DoesNotContain("<b>1</b>", mail.HtmlBody);
        Assert.Contains("&lt;b&gt;1&lt;/b&gt;", mail.HtmlBody);
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("12 34")]
    public void An_unusable_code_is_rejected(string code)
    {
        Assert.Throws<ArgumentException>(() => New().ActivationCode("awa@example.com", code, 15));
    }

    [Fact]
    public void A_missing_code_or_recipient_is_rejected()
    {
        Assert.ThrowsAny<ArgumentException>(() => New().ActivationCode("awa@example.com", null!, 15));
        Assert.Throws<ArgumentException>(() => New().ActivationCode("", Code, 15));
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-5)]
    [InlineData(1441)]
    public void An_invalid_validity_is_rejected(int minutes)
    {
        Assert.ThrowsAny<ArgumentException>(() => New().ActivationCode("awa@example.com", Code, minutes));
        Assert.ThrowsAny<ArgumentException>(() => New().PasswordResetLink("awa@example.com", ResetLink, minutes));
    }

    // --- Lien de réinitialisation ---

    [Fact]
    public void The_reset_email_contains_the_link_in_both_versions()
    {
        var mail = New().PasswordResetLink("awa@example.com", ResetLink, 30);

        Assert.Contains(ResetLink, mail.TextBody);
        // En HTML, le « & » de l'adresse est échappé, comme l'exige l'attribut href.
        var encoded = ResetLink.Replace("&", "&amp;");
        Assert.Contains("href=\"" + encoded + "\"", mail.HtmlBody);
        Assert.DoesNotContain(ResetLink, mail.HtmlBody);
    }

    [Fact]
    public void The_reset_link_is_never_in_the_subject()
    {
        var mail = New().PasswordResetLink("awa@example.com", ResetLink, 30);

        Assert.DoesNotContain("token", mail.Subject);
        Assert.Equal("Réinitialisez votre mot de passe 24Agent", mail.Subject);
    }

    [Fact]
    public void The_reset_email_states_the_validity_and_the_single_use()
    {
        var mail = New().PasswordResetLink("awa@example.com", ResetLink, 30);

        Assert.Contains("30 minutes", mail.TextBody);
        Assert.Contains("une seule fois", mail.TextBody);
        Assert.Contains("30 minutes", mail.HtmlBody);
    }

    [Fact]
    public void The_reset_email_tells_what_to_do_if_the_person_asked_nothing()
    {
        var mail = New().PasswordResetLink("awa@example.com", ResetLink, 30);

        Assert.Contains("Vous n’avez rien demandé", mail.TextBody);
        Assert.Contains("Vous n’avez rien demandé", mail.HtmlBody);
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("javascript:alert(1)")]
    [InlineData("/reset-password?token=abc")]
    [InlineData("ftp://app.example.com/x")]
    [InlineData("https://app.example.com/reset password")]
    [InlineData("https://app.example.com/\"onmouseover=\"x")]
    [InlineData("https://app.example.com/<script>")]
    [InlineData("https://app.example.com/x\r\nBcc: x@example.com")]
    public void An_unsafe_reset_link_is_rejected(string link)
    {
        Assert.Throws<ArgumentException>(() => New().PasswordResetLink("awa@example.com", link, 30));
    }

    [Fact]
    public void A_local_http_link_is_accepted_for_development()
    {
        var mail = New().PasswordResetLink("awa@example.com", "http://localhost:5080/reset-password?token=abc", 30);

        Assert.Contains("http://localhost:5080/reset-password?token=abc", mail.TextBody);
    }

    // --- Mot de passe modifié ---

    [Fact]
    public void The_password_changed_email_warns_and_explains_what_to_do()
    {
        var mail = New().PasswordChanged("awa@example.com");

        Assert.Equal("awa@example.com", mail.To);
        Assert.Equal("Votre mot de passe 24Agent a été modifié", mail.Subject);
        Assert.Contains("vient d’être modifié", mail.TextBody);
        Assert.Contains("Mot de passe oublié", mail.TextBody);
        Assert.Contains("Mot de passe oublié", mail.HtmlBody);
    }

    [Fact]
    public void The_password_changed_email_carries_no_link_and_no_code()
    {
        var mail = New().PasswordChanged("awa@example.com");

        Assert.DoesNotContain("href=", mail.HtmlBody);
        Assert.DoesNotContain("http", mail.TextBody);
    }

    [Fact]
    public void A_missing_recipient_is_rejected_for_every_template()
    {
        Assert.Throws<ArgumentException>(() => New().PasswordResetLink(" ", ResetLink, 30));
        Assert.Throws<ArgumentException>(() => New().PasswordChanged(""));
    }

    // --- Mise en page commune ---

    [Fact]
    public void Every_template_uses_the_brand_layout_with_inline_css_only()
    {
        foreach (var mail in AllTemplates(New()))
        {
            Assert.StartsWith("<!DOCTYPE html>", mail.HtmlBody);
            Assert.Contains("lang=\"fr\"", mail.HtmlBody);
            Assert.Contains("charset=\"utf-8\"", mail.HtmlBody);
            // Couleurs de la marque : sombre, crème, ambre.
            Assert.Contains("#0F1419", mail.HtmlBody);
            Assert.Contains("#F7F1E6", mail.HtmlBody);
            Assert.Contains("#FFB224", mail.HtmlBody);
            // CSS en ligne uniquement : pas de feuille de style, de script ni de police distante.
            Assert.Contains("style=\"", mail.HtmlBody);
            Assert.DoesNotContain("<style", mail.HtmlBody);
            Assert.DoesNotContain("<link", mail.HtmlBody);
            Assert.DoesNotContain("<script", mail.HtmlBody);
            Assert.DoesNotContain("@import", mail.HtmlBody);
        }
    }

    [Fact]
    public void Every_template_has_a_footer_and_a_plain_text_version_without_markup()
    {
        foreach (var mail in AllTemplates(New()))
        {
            Assert.Contains("24Agent by DVA Labs", mail.HtmlBody);
            Assert.Contains("24Agent by DVA Labs", mail.TextBody);
            Assert.Contains("ne pas y répondre", mail.HtmlBody);
            Assert.DoesNotContain("<", mail.TextBody);
            Assert.DoesNotContain("&amp;", mail.TextBody);
            Assert.False(string.IsNullOrWhiteSpace(mail.TextBody));
        }
    }

    [Fact]
    public void Subjects_are_distinct_and_safe_to_send()
    {
        var subjects = AllTemplates(New()).Select(m => m.Subject).ToList();

        Assert.Equal(subjects.Count, subjects.Distinct().Count());
        Assert.All(subjects, s =>
        {
            Assert.InRange(s.Length, 1, 255);
            Assert.DoesNotContain(s, c => char.IsControl(c));
        });
    }

    [Fact]
    public void Every_template_is_accepted_by_the_smtp_sender_validation()
    {
        var options = new EmailOptions { Host = "localhost", Port = 1025, FromAddress = "no-reply@example.com", UseStartTls = false };

        foreach (var mail in AllTemplates(New()))
        {
            var mime = SmtpEmailSender.BuildMessage(options, mail, DateTimeOffset.UtcNow);

            Assert.Equal(mail.Subject, mime.Subject);
            // Les deux versions sont bien présentes (multipart/alternative) ; le contenu exact dépend de MimeKit.
            Assert.Contains("DVA Labs", mime.HtmlBody);
            Assert.Contains("DVA Labs", mime.TextBody);
        }
    }

    // --- Logo ---

    [Fact]
    public void The_configured_logo_is_used_with_an_alternative_text()
    {
        foreach (var mail in AllTemplates(New()))
        {
            Assert.Contains("<img src=\"" + LogoUrl + "\"", mail.HtmlBody);
            Assert.Contains("alt=\"24Agent\"", mail.HtmlBody);
        }
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("pas une url")]
    [InlineData("/brand/email/24agent-logo-email.png")]
    [InlineData("javascript:alert(1)")]
    [InlineData("https://app.example.com/logo.png\" onerror=\"x")]
    public void Without_a_valid_logo_url_the_brand_name_is_written_in_text(string? logoUrl)
    {
        foreach (var mail in AllTemplates(New(logoUrl)))
        {
            Assert.DoesNotContain("<img", mail.HtmlBody);
            Assert.DoesNotContain("onerror", mail.HtmlBody);
            Assert.Contains(">Agent</span>", mail.HtmlBody);
        }
    }
}
