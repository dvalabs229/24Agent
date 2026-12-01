using DvaLabs.Agent24.Application.Abstractions;
using DvaLabs.Agent24.Application.Auth;
using Microsoft.EntityFrameworkCore;

namespace DvaLabs.Agent24.Infrastructure.Tests;

public sealed class LoginServiceTests : IDisposable
{
    private const string Email = "awa@example.com";
    private const string Password = AuthTestHost.StrongPassword;

    private readonly AuthTestHost _host = new();

    public void Dispose() => _host.Dispose();

    [Fact]
    public async Task An_activated_account_with_the_right_password_signs_in_and_gets_the_session_cookie()
    {
        await _host.ActivateAsync();

        var (outcome, setCookie) = await _host.LoginAsync(Email, Password);

        Assert.Equal(LoginOutcome.Succeeded, outcome);
        Assert.Contains("agent24.auth", setCookie);
    }

    [Fact]
    public async Task The_address_is_matched_ignoring_case_and_spaces()
    {
        await _host.ActivateAsync();

        var (outcome, _) = await _host.LoginAsync("  AWA@Example.com ", Password);

        Assert.Equal(LoginOutcome.Succeeded, outcome);
    }

    [Fact]
    public async Task A_wrong_password_is_invalid_credentials_without_a_cookie()
    {
        await _host.ActivateAsync();

        var (outcome, setCookie) = await _host.LoginAsync(Email, "Mauvais-mot-de-passe-1!");

        Assert.Equal(LoginOutcome.InvalidCredentials, outcome);
        Assert.DoesNotContain("agent24.auth", setCookie);
    }

    [Theory]
    [InlineData("inconnu@example.com")]
    [InlineData("")]
    [InlineData("   ")]
    public async Task An_unknown_address_looks_exactly_like_a_wrong_password(string email)
    {
        var (outcome, setCookie) = await _host.LoginAsync(email, Password);

        Assert.Equal(LoginOutcome.InvalidCredentials, outcome);
        Assert.Equal(string.Empty, setCookie);
        Assert.Equal(0, await _host.EmailCountAsync());
    }

    [Fact]
    public async Task Repeated_failures_lock_the_account_even_for_the_right_password()
    {
        await _host.ActivateAsync();

        var outcome = LoginOutcome.InvalidCredentials;
        for (var i = 0; i < 10 && outcome != LoginOutcome.LockedOut; i++)
            (outcome, _) = await _host.LoginAsync(Email, "Mauvais-mot-de-passe-1!");

        Assert.Equal(LoginOutcome.LockedOut, outcome);
        var (afterLock, setCookie) = await _host.LoginAsync(Email, Password);
        Assert.Equal(LoginOutcome.LockedOut, afterLock);
        Assert.DoesNotContain("agent24.auth", setCookie);
    }

    [Fact]
    public async Task The_lockout_ends_after_its_duration()
    {
        await _host.ActivateAsync();
        for (var i = 0; i < 10; i++)
            await _host.LoginAsync(Email, "Mauvais-mot-de-passe-1!");

        // Identity compare la fin du verrouillage à l'horloge système, pas à l'horloge manuelle du test : on la repousse
        // dans le passé en base, ce qui équivaut à « la durée de verrouillage (10 minutes) est écoulée ».
        await using (var db = _host.Db.CreateContext(null))
        {
            var user = await db.Users.SingleAsync(u => u.Email == Email);
            Assert.NotNull(user.LockoutEnd); // le compte était bien verrouillé
            user.LockoutEnd = new DateTimeOffset(2000, 1, 1, 0, 0, 0, TimeSpan.Zero);
            await db.SaveChangesAsync();
        }

        _host.Clock.Advance(TimeSpan.FromMinutes(11));
        var (outcome, _) = await _host.LoginAsync(Email, Password);

        Assert.Equal(LoginOutcome.Succeeded, outcome);
    }

    // ───────────── Compte non activé ─────────────

    [Fact]
    public async Task An_unactivated_account_with_the_right_password_is_not_activated_and_gets_no_session()
    {
        await _host.RegisterAndGetCodeAsync();

        var (outcome, setCookie) = await _host.LoginAsync(Email, Password);

        Assert.Equal(LoginOutcome.NotActivated, outcome);
        Assert.DoesNotContain("agent24.auth", setCookie);
    }

    [Fact]
    public async Task NotActivated_sends_a_new_code_once_the_delay_has_passed()
    {
        var oldCode = await _host.RegisterAndGetCodeAsync();
        _host.Clock.Advance(ActivationCodePolicy.ResendCooldown);

        var (outcome, _) = await _host.LoginAsync(Email, Password);

        Assert.Equal(LoginOutcome.NotActivated, outcome);
        Assert.Equal(2, await _host.EmailCountAsync(Email));
        var newCode = await _host.LatestCodeAsync(Email);
        if (oldCode != newCode)
            Assert.Equal(VerifyStatus.InvalidCode, (await _host.VerifyAsync(Email, oldCode)).Status);
        Assert.True((await _host.VerifyAsync(Email, newCode)).Succeeded);
    }

    [Fact]
    public async Task NotActivated_does_not_send_a_code_during_the_sixty_second_delay()
    {
        await _host.RegisterAndGetCodeAsync();

        var (first, _) = await _host.LoginAsync(Email, Password);
        var (second, _) = await _host.LoginAsync(Email, Password);

        Assert.Equal(LoginOutcome.NotActivated, first);
        Assert.Equal(LoginOutcome.NotActivated, second);
        Assert.Equal(1, await _host.EmailCountAsync(Email)); // seulement l'e-mail d'inscription
    }

    [Fact]
    public async Task NotActivated_resends_are_rate_limited()
    {
        using var host = new AuthTestHost(limits: o => o.ResendCode = new() { MaxPerIp = 100, MaxPerEmail = 1, WindowSeconds = 3600 });
        await host.RegisterAndGetCodeAsync();

        host.Clock.Advance(ActivationCodePolicy.ResendCooldown);
        var (first, _) = await host.LoginAsync(Email, Password);
        host.Clock.Advance(ActivationCodePolicy.ResendCooldown);
        var (second, _) = await host.LoginAsync(Email, Password);

        // Le compte reste « non activé », mais la limite d'envoi est tenue : un seul e-mail de plus.
        Assert.Equal(LoginOutcome.NotActivated, first);
        Assert.Equal(LoginOutcome.NotActivated, second);
        Assert.Equal(2, await host.EmailCountAsync(Email));
    }

    [Fact]
    public async Task An_unactivated_account_with_a_wrong_password_looks_like_any_wrong_password_and_sends_nothing()
    {
        await _host.RegisterAndGetCodeAsync();
        _host.Clock.Advance(TimeSpan.FromMinutes(5));

        var (outcome, setCookie) = await _host.LoginAsync(Email, "Mauvais-mot-de-passe-1!");

        // Sans le mot de passe exact, rien ne révèle que l'adresse attend une activation, et aucun e-mail ne part.
        Assert.Equal(LoginOutcome.InvalidCredentials, outcome);
        Assert.Equal(string.Empty, setCookie);
        Assert.Equal(1, await _host.EmailCountAsync(Email));
    }

    [Fact]
    public async Task Wrong_passwords_also_lock_an_unactivated_account()
    {
        await _host.RegisterAndGetCodeAsync();

        var outcome = LoginOutcome.InvalidCredentials;
        for (var i = 0; i < 10 && outcome != LoginOutcome.LockedOut; i++)
            (outcome, _) = await _host.LoginAsync(Email, "Mauvais-mot-de-passe-1!");

        Assert.Equal(LoginOutcome.LockedOut, outcome);
        // Verrouillé : même le bon mot de passe ne révèle plus rien.
        var (afterLock, _) = await _host.LoginAsync(Email, Password);
        Assert.Equal(LoginOutcome.LockedOut, afterLock);
    }

    [Fact]
    public async Task Activating_then_signing_in_works_end_to_end()
    {
        var code = await _host.RegisterAndGetCodeAsync();
        Assert.Equal(LoginOutcome.NotActivated, (await _host.LoginAsync(Email, Password)).Outcome);

        Assert.True((await _host.VerifyAsync(Email, code)).Succeeded);

        Assert.Equal(LoginOutcome.Succeeded, (await _host.LoginAsync(Email, Password)).Outcome);
    }
}
