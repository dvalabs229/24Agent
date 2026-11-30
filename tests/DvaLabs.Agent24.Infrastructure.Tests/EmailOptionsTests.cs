using DvaLabs.Agent24.Infrastructure.Options;

namespace DvaLabs.Agent24.Infrastructure.Tests;

public class EmailOptionsTests
{
    /// <summary>Réglages de production (Brevo) valides ; chaque test en dérive un cas.</summary>
    private static EmailOptions Valid(Action<EmailOptions>? configure = null)
    {
        var options = new EmailOptions
        {
            Host = "smtp-relay.brevo.com",
            Port = 587,
            User = "utilisateur-smtp",
            Password = "mot-de-passe-test",
            FromAddress = "no-reply@example.com",
            FromName = "24Agent",
            UseStartTls = true,
            TimeoutSeconds = 15,
        };
        configure?.Invoke(options);
        return options;
    }

    [Fact]
    public void The_section_is_named_Email()
    {
        Assert.Equal("Email", EmailOptions.SectionName);
    }

    [Fact]
    public void Brevo_style_options_are_valid()
    {
        Assert.Empty(Valid().Validate());
    }

    [Fact]
    public void Mailpit_style_options_without_authentication_are_valid()
    {
        var options = Valid(o =>
        {
            o.Host = "localhost";
            o.Port = 1025;
            o.User = "";
            o.Password = "";
            o.UseStartTls = false;
        });

        Assert.Empty(options.Validate());
        Assert.False(options.HasCredentials);
    }

    [Fact]
    public void Defaults_are_safe_for_production_but_still_invalid_until_configured()
    {
        var options = new EmailOptions();

        Assert.True(options.UseStartTls);
        Assert.Equal(587, options.Port);
        Assert.NotEmpty(options.Validate()); // Host et FromAddress manquent.
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    public void A_missing_host_is_rejected(string host)
    {
        var errors = Valid(o => o.Host = host).Validate();

        Assert.Contains(errors, e => e.Contains("Email:Host"));
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-1)]
    [InlineData(65536)]
    public void An_out_of_range_port_is_rejected(int port)
    {
        var errors = Valid(o => o.Port = port).Validate();

        Assert.Contains(errors, e => e.Contains("Email:Port"));
    }

    [Theory]
    [InlineData("")]
    [InlineData("pas-une-adresse")]
    [InlineData("a@")]
    [InlineData("Nom <a@example.com>")]
    [InlineData("a@example.com, b@example.com")]
    [InlineData("a@example.com\r\nBcc: x@example.com")]
    public void An_invalid_sender_address_is_rejected(string address)
    {
        var errors = Valid(o => o.FromAddress = address).Validate();

        Assert.Contains(errors, e => e.Contains("Email:FromAddress"));
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-5)]
    [InlineData(121)]
    public void An_out_of_range_timeout_is_rejected(int seconds)
    {
        var errors = Valid(o => o.TimeoutSeconds = seconds).Validate();

        Assert.Contains(errors, e => e.Contains("Email:TimeoutSeconds"));
    }

    [Fact]
    public void A_sender_name_with_a_line_break_is_rejected()
    {
        var errors = Valid(o => o.FromName = "24Agent\r\nBcc: x@example.com").Validate();

        Assert.Contains(errors, e => e.Contains("Email:FromName"));
    }

    [Fact]
    public void A_user_without_password_is_rejected()
    {
        var errors = Valid(o => o.Password = "").Validate();

        Assert.Contains(errors, e => e.Contains("Email:User") && e.Contains("Email:Password"));
    }

    [Fact]
    public void A_password_without_user_is_rejected()
    {
        var errors = Valid(o => o.User = "").Validate();

        Assert.Contains(errors, e => e.Contains("Email:User") && e.Contains("Email:Password"));
    }

    [Fact]
    public void Credentials_without_starttls_are_rejected()
    {
        var errors = Valid(o => o.UseStartTls = false).Validate();

        Assert.Contains(errors, e => e.Contains("Email:UseStartTls"));
    }

    [Fact]
    public void Error_messages_never_contain_the_password()
    {
        var errors = Valid(o => { o.Host = ""; o.UseStartTls = false; }).Validate();

        Assert.NotEmpty(errors);
        Assert.DoesNotContain(errors, e => e.Contains("mot-de-passe-test"));
    }
}
