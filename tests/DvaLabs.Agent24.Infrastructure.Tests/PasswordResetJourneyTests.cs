using DvaLabs.Agent24.Application.Abstractions;
using DvaLabs.Agent24.Application.Auth;
using DvaLabs.Agent24.Infrastructure.Auth;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.FileProviders;
using Microsoft.Extensions.Hosting;
using Microsoft.Net.Http.Headers;

namespace DvaLabs.Agent24.Infrastructure.Tests;

/// <summary>Parcours « mot de passe oublié » côté écrans (A4.2a) : réponse neutre, cookie de parcours, renvoi.</summary>
public sealed class PasswordResetJourneyTests
{
    private static readonly DateTimeOffset T0 = new(2026, 12, 2, 10, 0, 0, TimeSpan.Zero);

    private readonly ManualTimeProvider _clock = new(T0);
    private readonly EphemeralDataProtectionProvider _keys = new();
    private readonly StubResets _resets = new();
    private string? _browserCookie; // le cookie que le « navigateur » rejoue à la requête suivante

    /// <summary>Une requête : le navigateur envoie son cookie ; ce que la réponse pose est retenu pour la suivante.</summary>
    private (PasswordResetJourney Journey, DefaultHttpContext Http) NewRequest()
    {
        var http = new DefaultHttpContext();
        http.Request.Scheme = "https";
        if (_browserCookie is not null)
            http.Request.Headers.Cookie = $"{PendingActivation.ResetCookieName}={_browserCookie}";

        var cookies = new PendingActivation(_keys, new HttpContextAccessor { HttpContext = http }, _clock, new Env());
        return (new PasswordResetJourney(_resets, cookies, _clock), http);
    }

    private void Receive(DefaultHttpContext http)
    {
        if (http.Response.Headers.SetCookie.Count == 0) return;
        _browserCookie = SetCookieHeaderValue.Parse(http.Response.Headers.SetCookie.ToString()).Value.ToString();
    }

    [Fact]
    public async Task An_accepted_request_stores_the_normalized_address_and_goes_to_the_sent_screen()
    {
        var (journey, http) = NewRequest();

        var outcome = await journey.RequestAsync("  Fatou@Boutique-Demo.com ", "10.0.0.1");
        Receive(http);

        Assert.Equal(ForgotPasswordStep.Sent, outcome.Step);
        Assert.Equal("fatou@boutique-demo.com", _resets.Requests.Single().Email); // adresse normalisée envoyée au service
        Assert.Equal("10.0.0.1", _resets.Requests.Single().Ip);

        var pending = NewRequest().Journey.Current();
        Assert.NotNull(pending);
        Assert.Equal("fatou@boutique-demo.com", pending.Email);
        Assert.Equal(T0 + PasswordResetPolicy.ResendCooldown, pending.ResendAvailableAt);
    }

    [Fact]
    public async Task The_outcome_is_the_same_for_every_address_the_service_accepts()
    {
        // Le service renvoie « accepté » pour une adresse inconnue comme pour une adresse connue (réponse neutre) :
        // l'écran ne distingue rien, et pose le même cookie.
        var (first, http1) = NewRequest();
        var known = await first.RequestAsync("connu@exemple.com", null);
        var (second, http2) = NewRequest();
        var unknown = await second.RequestAsync("inconnu@exemple.com", null);

        Assert.Equal(known, unknown);
        Assert.Single(http1.Response.Headers.SetCookie);
        Assert.Single(http2.Response.Headers.SetCookie);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    public async Task A_blank_address_is_invalid_without_calling_the_service_or_setting_a_cookie(string? email)
    {
        var (journey, http) = NewRequest();

        var outcome = await journey.RequestAsync(email, null);

        Assert.Equal(ForgotPasswordStep.InvalidEmail, outcome.Step);
        Assert.Empty(_resets.Requests);
        Assert.Equal(0, http.Response.Headers.SetCookie.Count); // StringValues : Assert.Empty le lirait comme une chaîne null
    }

    [Fact]
    public async Task An_address_refused_by_the_service_is_invalid_and_sets_no_cookie()
    {
        _resets.Next = PasswordResetRequestResult.Malformed();
        var (journey, http) = NewRequest();

        var outcome = await journey.RequestAsync("pas-une-adresse", null);

        Assert.Equal(ForgotPasswordStep.InvalidEmail, outcome.Step);
        Assert.Equal(0, http.Response.Headers.SetCookie.Count); // StringValues : Assert.Empty le lirait comme une chaîne null
    }

    [Fact]
    public async Task A_rate_limited_request_stays_on_the_form_with_the_delay_and_sets_no_cookie()
    {
        _resets.Next = PasswordResetRequestResult.TooManyAttempts(TimeSpan.FromMinutes(4));
        var (journey, http) = NewRequest();

        var outcome = await journey.RequestAsync("fatou@exemple.com", null);

        Assert.Equal(ForgotPasswordStep.RateLimited, outcome.Step);
        Assert.Equal(TimeSpan.FromMinutes(4), outcome.RetryAfter);
        Assert.Equal(0, http.Response.Headers.SetCookie.Count); // StringValues : Assert.Empty le lirait comme une chaîne null
    }

    [Fact]
    public async Task A_request_made_during_the_cooldown_still_goes_to_the_sent_screen_with_the_remaining_delay()
    {
        _resets.Next = PasswordResetRequestResult.WaitBeforeRetrying(TimeSpan.FromSeconds(42));
        var (journey, http) = NewRequest();

        var outcome = await journey.RequestAsync("fatou@exemple.com", null);
        Receive(http);

        Assert.Equal(ForgotPasswordStep.Sent, outcome.Step);
        var pending = NewRequest().Journey.Current();
        Assert.NotNull(pending);
        Assert.Equal(T0.AddSeconds(42), pending.ResendAvailableAt); // le décompte reprend les 42 s réellement restantes
    }

    [Fact]
    public void Without_a_cookie_there_is_no_current_request()
    {
        Assert.Null(NewRequest().Journey.Current());
    }

    [Fact]
    public async Task Resend_without_a_journey_asks_to_start_over_and_calls_nothing()
    {
        var (journey, _) = NewRequest();

        var outcome = await journey.ResendAsync(null);

        Assert.Equal(ResendResetStep.NoJourney, outcome.Step);
        Assert.Empty(_resets.Requests);
    }

    [Fact]
    public async Task Resend_too_early_reports_the_remaining_delay_and_keeps_the_cookie()
    {
        await StartJourneyAsync();
        _clock.Advance(TimeSpan.FromSeconds(18));
        _resets.Next = PasswordResetRequestResult.WaitBeforeRetrying(TimeSpan.FromSeconds(42));
        var (journey, http) = NewRequest();

        var outcome = await journey.ResendAsync(null);

        Assert.Equal(ResendResetStep.TooSoon, outcome.Step);
        Assert.Equal(TimeSpan.FromSeconds(42), outcome.RetryAfter);
        Assert.Equal(0, http.Response.Headers.SetCookie.Count); // StringValues : Assert.Empty le lirait comme une chaîne null
        Assert.Equal(T0 + PasswordResetPolicy.ResendCooldown, NewRequest().Journey.Current()!.ResendAvailableAt);
    }

    [Fact]
    public async Task Resend_after_the_cooldown_sends_again_to_the_same_address_and_restarts_the_countdown()
    {
        await StartJourneyAsync();
        _clock.Advance(TimeSpan.FromSeconds(61));
        _resets.Next = PasswordResetRequestResult.Neutral();
        var (journey, http) = NewRequest();

        var outcome = await journey.ResendAsync("10.0.0.2");
        Receive(http);

        Assert.Equal(ResendResetStep.Sent, outcome.Step);
        Assert.Equal("fatou@boutique-demo.com", _resets.Requests.Last().Email);
        Assert.Equal("10.0.0.2", _resets.Requests.Last().Ip);
        Assert.Equal(T0.AddSeconds(61) + PasswordResetPolicy.ResendCooldown, NewRequest().Journey.Current()!.ResendAvailableAt);
    }

    [Fact]
    public async Task Resend_when_rate_limited_reports_the_delay()
    {
        await StartJourneyAsync();
        _resets.Next = PasswordResetRequestResult.TooManyAttempts(TimeSpan.FromMinutes(2));
        var (journey, http) = NewRequest();

        var outcome = await journey.ResendAsync(null);

        Assert.Equal(ResendResetStep.RateLimited, outcome.Step);
        Assert.Equal(TimeSpan.FromMinutes(2), outcome.RetryAfter);
        Assert.Equal(0, http.Response.Headers.SetCookie.Count); // StringValues : Assert.Empty le lirait comme une chaîne null
    }

    [Fact]
    public async Task The_journey_ends_after_30_minutes()
    {
        await StartJourneyAsync();
        _clock.Advance(TimeSpan.FromMinutes(30));

        Assert.Null(NewRequest().Journey.Current());
        Assert.Equal(ResendResetStep.NoJourney, (await NewRequest().Journey.ResendAsync(null)).Step);
    }

    [Theory]
    [InlineData("Awa@Exemple.com", "awa@exemple.com")]
    [InlineData("  awa@exemple.com  ", "awa@exemple.com")]
    [InlineData("AWA@EXEMPLE.COM", "awa@exemple.com")]
    public void Normalize_trims_and_lowercases(string input, string expected)
    {
        Assert.Equal(expected, PasswordResetJourney.Normalize(input));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("  ")]
    public void Normalize_returns_null_for_blank_input(string? input)
    {
        Assert.Null(PasswordResetJourney.Normalize(input));
    }

    private async Task StartJourneyAsync()
    {
        var (journey, http) = NewRequest();
        await journey.RequestAsync("fatou@boutique-demo.com", null);
        Receive(http);
    }

    private sealed class StubResets : IPasswordResetService
    {
        public List<(string Email, string? Ip)> Requests { get; } = [];
        public PasswordResetRequestResult Next { get; set; } = PasswordResetRequestResult.Neutral();

        public Task<PasswordResetRequestResult> RequestAsync(string email, string? ipAddress = null, CancellationToken ct = default)
        {
            Requests.Add((email, ipAddress));
            return Task.FromResult(Next);
        }

        public Task<bool> ValidateTokenAsync(Guid userId, string token, CancellationToken ct = default) => throw new NotSupportedException();

        public Task<string?> FindEmailForTokenAsync(Guid userId, string token, CancellationToken ct = default) => throw new NotSupportedException();

        public Task<PasswordResetResult> ResetAsync(Guid userId, string token, string newPassword, CancellationToken ct = default) =>
            throw new NotSupportedException();
    }

    private sealed class Env : IHostEnvironment
    {
        public string EnvironmentName { get; set; } = Environments.Production;
        public string ApplicationName { get; set; } = "DvaLabs.Agent24.Tests";
        public string ContentRootPath { get; set; } = AppContext.BaseDirectory;
        public IFileProvider ContentRootFileProvider { get; set; } = new NullFileProvider();
    }
}
