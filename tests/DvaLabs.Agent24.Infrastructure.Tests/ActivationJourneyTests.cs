using DvaLabs.Agent24.Application.Abstractions;
using DvaLabs.Agent24.Application.Auth;
using DvaLabs.Agent24.Infrastructure.Auth;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Net.Http.Headers;

namespace DvaLabs.Agent24.Infrastructure.Tests;

/// <summary>
/// Parcours d'activation de l'écran /activate (A3.4) : cookie du parcours, saisie du code, connexion automatique,
/// renvoi, changement d'adresse. Chaque appel est une « requête » d'un navigateur qui rejoue ses cookies.
/// </summary>
public sealed class ActivationJourneyTests : IDisposable
{
    private const string Email = "awa@example.com";
    private const string SessionCookie = "agent24.auth";
    private static readonly string JourneyCookie = PendingActivation.CookieName;

    private readonly AuthTestHost _host = new();

    public void Dispose() => _host.Dispose();

    // ───────────── Outils ─────────────

    /// <summary>Un navigateur : garde les cookies reçus (Set-Cookie) et les renvoie, supprime ceux qui expirent.</summary>
    private sealed class Browser(AuthTestHost host)
    {
        private readonly Dictionary<string, string> _cookies = new();

        /// <summary>Noms des cookies posés ou supprimés par la dernière requête.</summary>
        public List<string> LastSetCookies { get; private set; } = [];

        public bool Has(string name) => _cookies.ContainsKey(name);

        public async Task<T> RunAsync<T>(Func<IServiceProvider, Task<T>> action)
        {
            await using var scope = host.Provider.CreateAsyncScope();
            var http = new DefaultHttpContext { RequestServices = scope.ServiceProvider };
            if (_cookies.Count > 0)
                http.Request.Headers.Cookie = string.Join("; ", _cookies.Select(c => $"{c.Key}={c.Value}"));
            scope.ServiceProvider.GetRequiredService<IHttpContextAccessor>().HttpContext = http;

            var result = await action(scope.ServiceProvider);

            LastSetCookies = [];
            foreach (var header in http.Response.Headers.SetCookie)
            {
                var cookie = SetCookieHeaderValue.Parse(header!);
                var name = cookie.Name.ToString();
                LastSetCookies.Add(name);

                var value = cookie.Value.ToString();
                var expired = cookie.Expires is { } expires && expires <= host.Clock.GetUtcNow();
                if (expired || value.Length == 0)
                    _cookies.Remove(name);
                else
                    _cookies[name] = value;
            }

            return result;
        }

        public Task<T> JourneyAsync<T>(Func<ActivationJourney, Task<T>> action) =>
            RunAsync(sp => action(sp.GetRequiredService<ActivationJourney>()));

        public Task<PendingAccount?> CurrentAsync() => JourneyAsync(j => j.CurrentAsync());

        public Task<ActivationAttempt> SubmitAsync(string? code) => JourneyAsync(j => j.SubmitCodeAsync(code));

        public Task<ResendCodeResult?> ResendAsync() => JourneyAsync(j => j.ResendAsync());

        public Task<ChangeEmailResult?> ChangeEmailAsync(string? email) => JourneyAsync(j => j.ChangeEmailAsync(email));

        public async Task StartAsync(Guid userId) =>
            await RunAsync(sp =>
            {
                sp.GetRequiredService<PendingActivation>().Start(userId);
                return Task.FromResult(0);
            });
    }

    /// <summary>Inscrit un compte et ouvre son parcours comme le fait /register. Renvoie le navigateur et le code reçu.</summary>
    private static async Task<(Browser Browser, string Code)> RegisteredAsync(AuthTestHost host, string email = Email)
    {
        var code = await host.RegisterAndGetCodeAsync(email);
        var user = await host.UserAsync(email);
        var browser = new Browser(host);
        await browser.StartAsync(user.Id);
        return (browser, code);
    }

    // ───────────── Compte du parcours ─────────────

    [Fact]
    public async Task Current_returns_the_account_designated_by_the_cookie()
    {
        var (browser, _) = await RegisteredAsync(_host);

        var account = await browser.CurrentAsync();

        Assert.NotNull(account);
        Assert.Equal(Email, account.Email);
    }

    [Fact]
    public async Task Without_a_cookie_there_is_no_account()
    {
        await _host.RegisterAndGetCodeAsync();

        Assert.Null(await new Browser(_host).CurrentAsync());
    }

    [Fact]
    public async Task Current_tells_when_a_new_code_can_be_requested()
    {
        var (browser, _) = await RegisteredAsync(_host);

        var account = await browser.CurrentAsync();
        Assert.NotNull(account);
        Assert.Equal(AuthTestHost.T0.Add(ActivationCodePolicy.ResendCooldown), account.ResendAvailableAt);
        Assert.Equal(TimeSpan.FromSeconds(60), ActivationCountdown.Remaining(account.ResendAvailableAt, _host.Clock.GetUtcNow()));

        _host.Clock.Advance(TimeSpan.FromSeconds(18));
        account = await browser.CurrentAsync();
        Assert.Equal(TimeSpan.FromSeconds(42), ActivationCountdown.Remaining(account!.ResendAvailableAt, _host.Clock.GetUtcNow()));

        _host.Clock.Advance(TimeSpan.FromSeconds(42));
        account = await browser.CurrentAsync();
        Assert.Equal(TimeSpan.Zero, ActivationCountdown.Remaining(account!.ResendAvailableAt, _host.Clock.GetUtcNow()));
    }

    [Fact]
    public async Task A_cookie_for_an_account_activated_elsewhere_is_dropped()
    {
        var (browser, code) = await RegisteredAsync(_host);
        Assert.True((await _host.VerifyAsync(Email, code)).Succeeded); // activé depuis un autre appareil

        Assert.Null(await browser.CurrentAsync());
        Assert.False(browser.Has(JourneyCookie));
    }

    [Fact]
    public async Task A_cookie_for_an_account_that_no_longer_exists_is_dropped()
    {
        var browser = new Browser(_host);
        await browser.StartAsync(Guid.NewGuid());

        Assert.Null(await browser.CurrentAsync());
        Assert.False(browser.Has(JourneyCookie));
    }

    // ───────────── Connexion d'un compte non activé ─────────────

    [Fact]
    public async Task StartForLogin_opens_the_journey_of_an_unactivated_account_whatever_the_case_of_the_address()
    {
        await _host.RegisterAndGetCodeAsync();
        var browser = new Browser(_host);

        var started = await browser.JourneyAsync(j => j.StartForLoginAsync("  AWA@Example.com "));

        Assert.True(started);
        Assert.True(browser.Has(JourneyCookie));
        Assert.Equal(Email, (await browser.CurrentAsync())!.Email);
    }

    [Fact]
    public async Task StartForLogin_refuses_an_activated_account()
    {
        await _host.ActivateAsync();
        var browser = new Browser(_host);

        Assert.False(await browser.JourneyAsync(j => j.StartForLoginAsync(Email)));
        Assert.False(browser.Has(JourneyCookie));
    }

    [Theory]
    [InlineData("inconnu@example.com")]
    [InlineData("")]
    [InlineData("   ")]
    public async Task StartForLogin_refuses_an_unknown_or_blank_address(string email)
    {
        await _host.RegisterAndGetCodeAsync();
        var browser = new Browser(_host);

        Assert.False(await browser.JourneyAsync(j => j.StartForLoginAsync(email)));
        Assert.False(browser.Has(JourneyCookie));
    }

    [Fact]
    public async Task Logging_in_an_unactivated_account_leads_to_activation_then_to_a_session()
    {
        var code = await _host.RegisterAndGetCodeAsync();
        var browser = new Browser(_host);

        var outcome = await browser.RunAsync(sp =>
            sp.GetRequiredService<ILoginService>().LoginAsync(Email, AuthTestHost.StrongPassword));
        Assert.Equal(LoginOutcome.NotActivated, outcome);
        Assert.False(browser.Has(SessionCookie));

        Assert.True(await browser.JourneyAsync(j => j.StartForLoginAsync(Email)));
        var attempt = await browser.SubmitAsync(code);

        Assert.True(attempt.Succeeded);
        Assert.True(browser.Has(SessionCookie));
    }

    // ───────────── Saisie du code ─────────────

    [Fact]
    public async Task The_right_code_activates_the_account_signs_in_and_ends_the_journey()
    {
        var (browser, code) = await RegisteredAsync(_host);

        var attempt = await browser.SubmitAsync(code);

        Assert.Equal(ActivationStep.Succeeded, attempt.Step);
        Assert.True(browser.Has(SessionCookie));
        Assert.False(browser.Has(JourneyCookie));
        Assert.True((await _host.UserAsync(Email)).EmailConfirmed);
    }

    [Fact]
    public async Task A_code_typed_with_a_space_is_accepted()
    {
        var (browser, code) = await RegisteredAsync(_host);

        var attempt = await browser.SubmitAsync(code[..3] + " " + code[3..]);

        Assert.True(attempt.Succeeded);
    }

    [Fact]
    public async Task Once_activated_the_journey_is_over()
    {
        var (browser, code) = await RegisteredAsync(_host);
        Assert.True((await browser.SubmitAsync(code)).Succeeded);

        Assert.Equal(ActivationStep.NoJourney, (await browser.SubmitAsync(code)).Step);
    }

    [Fact]
    public async Task A_wrong_code_says_how_many_attempts_remain_and_opens_no_session()
    {
        var (browser, code) = await RegisteredAsync(_host);

        var attempt = await browser.SubmitAsync(AuthTestHost.WrongCodeFor(code));

        Assert.Equal(ActivationStep.WrongCode, attempt.Step);
        Assert.Equal(ActivationCodePolicy.MaxAttempts - 1, attempt.AttemptsRemaining);
        Assert.False(browser.Has(SessionCookie));
        Assert.True(browser.Has(JourneyCookie)); // le parcours continue
        Assert.False((await _host.UserAsync(Email)).EmailConfirmed);
    }

    [Fact]
    public async Task Five_wrong_codes_block_the_code_even_for_the_right_one()
    {
        var (browser, code) = await RegisteredAsync(_host);
        var wrong = AuthTestHost.WrongCodeFor(code);

        ActivationAttempt last = new(ActivationStep.NoJourney);
        for (var i = 0; i < ActivationCodePolicy.MaxAttempts; i++)
            last = await browser.SubmitAsync(wrong);
        Assert.Equal(ActivationStep.Blocked, last.Step);

        var right = await browser.SubmitAsync(code);
        Assert.Equal(ActivationStep.Blocked, right.Step);
        Assert.False(browser.Has(SessionCookie));
    }

    [Fact]
    public async Task A_new_code_unblocks_the_journey()
    {
        var (browser, code) = await RegisteredAsync(_host);
        for (var i = 0; i < ActivationCodePolicy.MaxAttempts; i++)
            await browser.SubmitAsync(AuthTestHost.WrongCodeFor(code));
        _host.Clock.Advance(ActivationCodePolicy.ResendCooldown);

        var resend = await browser.ResendAsync();
        Assert.Equal(ResendStatus.Sent, resend!.Status);

        var attempt = await browser.SubmitAsync(await _host.LatestCodeAsync(Email));
        Assert.True(attempt.Succeeded);
    }

    [Fact]
    public async Task An_expired_code_is_reported_as_expired()
    {
        var (browser, code) = await RegisteredAsync(_host);
        _host.Clock.Advance(ActivationCodePolicy.Validity);

        var attempt = await browser.SubmitAsync(code);

        Assert.Equal(ActivationStep.Expired, attempt.Step);
        Assert.False(browser.Has(SessionCookie));
    }

    [Theory]
    [InlineData("12345")]
    [InlineData("1234567")]
    [InlineData("abcdef")]
    [InlineData("12a456")]
    [InlineData("")]
    [InlineData("   ")]
    public async Task A_malformed_code_is_refused_without_costing_an_attempt(string input)
    {
        var (browser, _) = await RegisteredAsync(_host);

        var attempt = await browser.SubmitAsync(input);

        Assert.Equal(ActivationStep.MalformedCode, attempt.Step);
        Assert.Equal(0, (await _host.CodeRowAsync(Email)).Attempts);
    }

    [Fact]
    public async Task A_malformed_code_does_not_use_up_the_rate_limit()
    {
        using var host = new AuthTestHost(limits: o => o.Activate = new() { MaxPerIp = 100, MaxPerEmail = 1, WindowSeconds = 3600 });
        var (browser, code) = await RegisteredAsync(host);

        Assert.Equal(ActivationStep.MalformedCode, (await browser.SubmitAsync("123")).Step);
        Assert.Equal(ActivationStep.MalformedCode, (await browser.SubmitAsync("abc")).Step);

        Assert.True((await browser.SubmitAsync(code)).Succeeded);
    }

    [Fact]
    public async Task Too_many_attempts_are_rate_limited_with_a_wait_time_and_no_session()
    {
        using var host = new AuthTestHost(limits: o => o.Activate = new() { MaxPerIp = 100, MaxPerEmail = 1, WindowSeconds = 3600 });
        var (browser, code) = await RegisteredAsync(host);

        Assert.Equal(ActivationStep.WrongCode, (await browser.SubmitAsync(AuthTestHost.WrongCodeFor(code))).Step);
        var limited = await browser.SubmitAsync(code); // même le bon code : la limite passe d'abord

        Assert.Equal(ActivationStep.RateLimited, limited.Step);
        Assert.True(limited.RetryAfter > TimeSpan.Zero);
        Assert.False(browser.Has(SessionCookie));
    }

    [Fact]
    public async Task Without_a_journey_nothing_can_be_submitted()
    {
        await _host.RegisterAndGetCodeAsync();

        var attempt = await new Browser(_host).SubmitAsync("123456");

        Assert.Equal(ActivationStep.NoJourney, attempt.Step);
        Assert.Equal(0, (await _host.CodeRowAsync(Email)).Attempts);
    }

    [Fact]
    public async Task A_code_activated_elsewhere_meanwhile_ends_the_journey()
    {
        var (browser, code) = await RegisteredAsync(_host);
        Assert.True((await _host.VerifyAsync(Email, code)).Succeeded);

        var attempt = await browser.SubmitAsync(code);

        Assert.Equal(ActivationStep.NoJourney, attempt.Step);
        Assert.False(browser.Has(SessionCookie));
        Assert.False(browser.Has(JourneyCookie));
    }

    // ───────────── Renvoi du code ─────────────

    [Fact]
    public async Task Resend_without_a_journey_does_nothing()
    {
        await _host.RegisterAndGetCodeAsync();

        Assert.Null(await new Browser(_host).ResendAsync());
        Assert.Equal(1, await _host.EmailCountAsync(Email));
    }

    [Fact]
    public async Task Resend_within_sixty_seconds_is_refused_and_says_how_long_to_wait()
    {
        var (browser, _) = await RegisteredAsync(_host);
        _host.Clock.Advance(TimeSpan.FromSeconds(18));

        var result = await browser.ResendAsync();

        Assert.Equal(ResendStatus.TooSoon, result!.Status);
        Assert.Equal(TimeSpan.FromSeconds(42), result.RetryAfter);
        Assert.Equal(1, await _host.EmailCountAsync(Email));
        Assert.DoesNotContain(JourneyCookie, browser.LastSetCookies); // refusé : le parcours n'est pas prolongé
    }

    [Fact]
    public async Task Resend_after_the_delay_sends_a_code_to_the_account_of_the_cookie_and_extends_the_journey()
    {
        var (browser, _) = await RegisteredAsync(_host);
        _host.Clock.Advance(ActivationCodePolicy.ResendCooldown);

        var result = await browser.ResendAsync();

        Assert.Equal(ResendStatus.Sent, result!.Status);
        Assert.Equal(2, await _host.EmailCountAsync(Email));
        Assert.Contains(JourneyCookie, browser.LastSetCookies);
        // Un nouveau délai de 60 secondes repart.
        var account = await browser.CurrentAsync();
        Assert.Equal(TimeSpan.FromSeconds(60), ActivationCountdown.Remaining(account!.ResendAvailableAt, _host.Clock.GetUtcNow()));
    }

    [Fact]
    public async Task Resend_is_rate_limited()
    {
        using var host = new AuthTestHost(limits: o => o.ResendCode = new() { MaxPerIp = 100, MaxPerEmail = 1, WindowSeconds = 3600 });
        var (browser, _) = await RegisteredAsync(host);

        host.Clock.Advance(ActivationCodePolicy.ResendCooldown);
        Assert.Equal(ResendStatus.Sent, (await browser.ResendAsync())!.Status);
        host.Clock.Advance(ActivationCodePolicy.ResendCooldown);
        var limited = await browser.ResendAsync();

        Assert.Equal(ResendStatus.RateLimited, limited!.Status);
        Assert.True(limited.RetryAfter > TimeSpan.Zero);
        Assert.Equal(2, await host.EmailCountAsync(Email));
    }

    // ───────────── Modifier l'e-mail ─────────────

    [Fact]
    public async Task ChangeEmail_moves_the_account_and_sends_the_code_to_the_new_address()
    {
        var (browser, _) = await RegisteredAsync(_host);

        var result = await browser.ChangeEmailAsync("fatou@example.com");

        Assert.Equal(ChangeEmailStatus.Changed, result!.Status);
        Assert.Equal("fatou@example.com", result.NewEmail);
        Assert.Contains(JourneyCookie, browser.LastSetCookies);
        // Le cookie désigne l'utilisateur : l'écran affiche maintenant la nouvelle adresse.
        Assert.Equal("fatou@example.com", (await browser.CurrentAsync())!.Email);
        Assert.Equal(1, await _host.EmailCountAsync("fatou@example.com"));

        var attempt = await browser.SubmitAsync(await _host.LatestCodeAsync("fatou@example.com"));
        Assert.True(attempt.Succeeded);
        Assert.Equal("fatou@example.com", (await _host.UserAsync("fatou@example.com")).Email);
    }

    [Fact]
    public async Task ChangeEmail_to_the_same_address_changes_nothing()
    {
        var (browser, _) = await RegisteredAsync(_host);

        var result = await browser.ChangeEmailAsync("  AWA@example.com ");

        Assert.Equal(ChangeEmailStatus.SameEmail, result!.Status);
        Assert.Equal(1, await _host.EmailCountAsync());
        Assert.DoesNotContain(JourneyCookie, browser.LastSetCookies);
    }

    [Fact]
    public async Task ChangeEmail_to_an_address_of_another_account_is_refused()
    {
        var (browser, _) = await RegisteredAsync(_host);
        await _host.RegisterAndGetCodeAsync("autre@example.com", "Autre entreprise");

        var result = await browser.ChangeEmailAsync("autre@example.com");

        Assert.Equal(ChangeEmailStatus.EmailAlreadyUsed, result!.Status);
        Assert.Equal(Email, (await browser.CurrentAsync())!.Email);
        Assert.DoesNotContain(JourneyCookie, browser.LastSetCookies);
    }

    [Theory]
    [InlineData("pas-un-email")]
    [InlineData("Nom <a@b.com>")]
    [InlineData("")]
    public async Task ChangeEmail_to_an_invalid_address_is_refused(string input)
    {
        var (browser, _) = await RegisteredAsync(_host);

        var result = await browser.ChangeEmailAsync(input);

        Assert.Equal(ChangeEmailStatus.InvalidEmail, result!.Status);
        Assert.Equal(Email, (await browser.CurrentAsync())!.Email);
    }

    [Fact]
    public async Task ChangeEmail_without_a_journey_does_nothing()
    {
        await _host.RegisterAndGetCodeAsync();

        Assert.Null(await new Browser(_host).ChangeEmailAsync("fatou@example.com"));
        Assert.Equal(Email, (await _host.UserAsync(Email)).Email);
    }

    [Fact]
    public async Task ChangeEmail_is_rate_limited()
    {
        using var host = new AuthTestHost(limits: o => o.ResendCode = new() { MaxPerIp = 100, MaxPerEmail = 1, WindowSeconds = 3600 });
        var (browser, _) = await RegisteredAsync(host);

        Assert.Equal(ChangeEmailStatus.Changed, (await browser.ChangeEmailAsync("fatou@example.com"))!.Status);
        // Même adresse cible : la limite se compte sur la nouvelle adresse (on protège le destinataire).
        var limited = await browser.ChangeEmailAsync("fatou@example.com");

        Assert.Equal(ChangeEmailStatus.RateLimited, limited!.Status);
        Assert.True(limited.RetryAfter > TimeSpan.Zero);
    }
}
