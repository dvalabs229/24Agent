using System.Net;
using DvaLabs.Agent24.Application.Abstractions;
using DvaLabs.Agent24.Web.Tests.Support;
using Microsoft.Extensions.Logging;

namespace DvaLabs.Agent24.Web.Tests;

/// <summary>Les utilitaires ajoutés pour A5.1b : en-têtes et cookies d'une réponse, lien de réinitialisation, journaux capturés.</summary>
public sealed class SupportHelpersTests
{
    private static PageResponse ResponseWith(Dictionary<string, string[]> headers) =>
        new(HttpStatusCode.OK, new Uri("https://localhost/"), null, "", headers);

    [Fact]
    public void Headers_are_read_whatever_their_case()
    {
        var response = ResponseWith(new() { ["Referrer-Policy"] = ["no-referrer"] });

        Assert.Equal("no-referrer", response.Header("referrer-policy"));
        Assert.Null(response.Header("X-Absent"));
    }

    [Fact]
    public void Cookie_names_and_attributes_are_read_without_their_values()
    {
        var response = ResponseWith(new()
        {
            ["set-cookie"] =
            [
                "agent24.auth=valeur-secrete; path=/; secure; samesite=lax; httponly",
                "autre=1; path=/x",
            ],
        });

        Assert.Equal(new[] { "agent24.auth", "autre" }, response.CookieNames.ToArray());
        Assert.Equal(new[] { "path=/", "secure", "samesite=lax", "httponly" }, response.CookieAttributes("agent24.auth")!.ToArray());
        Assert.Equal(new[] { "path=/x" }, response.CookieAttributes("autre")!.ToArray());
        Assert.Null(response.CookieAttributes("absent"));
    }

    [Fact]
    public void A_response_without_cookies_has_none()
    {
        var response = ResponseWith(new());

        Assert.Empty(response.SetCookies);
        Assert.Empty(response.CookieNames);
    }

    [Fact]
    public void The_fake_sender_finds_the_last_reset_link_and_counts_them()
    {
        var sender = new FakeEmailSender();
        Send(sender, "awa@example.test", "Votre code d’activation 24Agent", "Bonjour,\n\n    482913\n");
        Send(sender, "awa@example.test", "Réinitialisation", "Réinitialiser :\nhttps://app.test/reset-password?uid=ab12&token=cd%2Bef\n\nCe lien est valable 30 minutes.");
        Send(sender, "Awa@Example.test", "Réinitialisation", "Réinitialiser :\nhttps://app.test/reset-password?uid=ab12&token=gh%2Fij\n");

        var link = sender.LastResetLinkFor("awa@example.test");

        Assert.NotNull(link);
        Assert.Equal("/reset-password?uid=ab12&token=gh%2Fij", link!.PathAndQuery);
        Assert.Equal(2, sender.CountResetLinksFor("awa@example.test"));
        Assert.Equal(0, sender.CountResetLinksFor("autre@example.test"));
        Assert.Null(sender.LastResetLinkFor("autre@example.test"));
    }

    [Fact]
    public void The_log_capture_keeps_messages_and_exceptions_with_their_category_and_level()
    {
        using var provider = new CapturingLoggerProvider();
        var logger = provider.CreateLogger("Test.Categorie");

        logger.LogWarning("Bonjour {Nom}", "Awa");
        logger.LogError(new InvalidOperationException("détail de l'erreur"), "Échec");

        var entries = provider.Entries;
        Assert.Equal(2, entries.Count);
        Assert.Equal(new LogEntry("Test.Categorie", LogLevel.Warning, "Bonjour Awa"), entries[0]);
        Assert.Equal(LogLevel.Error, entries[1].Level);
        Assert.Contains("Échec", entries[1].Message);
        Assert.Contains("détail de l'erreur", entries[1].Message);
    }

    private static void Send(FakeEmailSender sender, string to, string subject, string textBody) =>
        sender.SendAsync(new EmailMessage(to, subject, "<p/>", textBody)).Wait();
}
