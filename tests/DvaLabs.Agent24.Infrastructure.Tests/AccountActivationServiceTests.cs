using DvaLabs.Agent24.Application.Abstractions;
using DvaLabs.Agent24.Application.Auth;
using DvaLabs.Agent24.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace DvaLabs.Agent24.Infrastructure.Tests;

public sealed class AccountActivationServiceTests : IDisposable
{
    private const string Email = "awa@example.com";

    private readonly AuthTestHost _host = new();

    public void Dispose() => _host.Dispose();

    private async Task<bool> IsActivatedAsync(string email = Email) => (await _host.UserAsync(email)).EmailConfirmed;

    // ───────────── Vérification du code ─────────────

    [Fact]
    public async Task The_right_code_activates_the_account_and_consumes_the_code()
    {
        var code = await _host.RegisterAndGetCodeAsync();

        var result = await _host.VerifyAsync(Email, code);

        Assert.Equal(VerifyStatus.Succeeded, result.Status);
        Assert.True(result.Succeeded);
        var user = await _host.UserAsync(Email);
        Assert.Equal(user.Id, result.UserId);
        Assert.True(user.EmailConfirmed);
        Assert.NotNull((await _host.CodeRowAsync(Email)).ConsumedAt);
    }

    [Fact]
    public async Task Email_matching_ignores_case_and_surrounding_spaces()
    {
        var code = await _host.RegisterAndGetCodeAsync();

        var result = await _host.VerifyAsync("  AWA@Example.COM ", code);

        Assert.True(result.Succeeded);
    }

    [Fact]
    public async Task A_code_typed_with_a_space_in_the_middle_is_accepted()
    {
        var code = await _host.RegisterAndGetCodeAsync();

        var result = await _host.VerifyAsync(Email, code[..3] + " " + code[3..]);

        Assert.True(result.Succeeded);
    }

    [Fact]
    public async Task A_wrong_code_is_refused_counted_and_reports_the_remaining_attempts()
    {
        var code = await _host.RegisterAndGetCodeAsync();

        var result = await _host.VerifyAsync(Email, AuthTestHost.WrongCodeFor(code));

        Assert.Equal(VerifyStatus.InvalidCode, result.Status);
        Assert.Equal(ActivationCodePolicy.MaxAttempts - 1, result.AttemptsRemaining);
        Assert.False(await IsActivatedAsync());
        Assert.Equal(1, (await _host.CodeRowAsync(Email)).Attempts);
    }

    [Fact]
    public async Task Five_wrong_codes_block_the_code_even_for_the_right_one_afterwards()
    {
        var code = await _host.RegisterAndGetCodeAsync();
        var wrong = AuthTestHost.WrongCodeFor(code);

        for (var attempt = 1; attempt <= 4; attempt++)
        {
            var result = await _host.VerifyAsync(Email, wrong);
            Assert.Equal(VerifyStatus.InvalidCode, result.Status);
            Assert.Equal(ActivationCodePolicy.MaxAttempts - attempt, result.AttemptsRemaining);
        }

        // Le cinquième essai raté invalide le code.
        Assert.Equal(VerifyStatus.Blocked, (await _host.VerifyAsync(Email, wrong)).Status);

        // Le bon code ne passe plus, et ne compte plus d'essai.
        Assert.Equal(VerifyStatus.Blocked, (await _host.VerifyAsync(Email, code)).Status);
        Assert.False(await IsActivatedAsync());
        Assert.Equal(ActivationCodePolicy.MaxAttempts, (await _host.CodeRowAsync(Email)).Attempts);
    }

    [Fact]
    public async Task The_fifth_attempt_still_works_when_it_is_the_right_code()
    {
        var code = await _host.RegisterAndGetCodeAsync();
        var wrong = AuthTestHost.WrongCodeFor(code);
        for (var i = 0; i < 4; i++)
            await _host.VerifyAsync(Email, wrong);

        var result = await _host.VerifyAsync(Email, code);

        Assert.True(result.Succeeded);
        Assert.True(await IsActivatedAsync());
    }

    [Fact]
    public async Task A_blocked_code_is_replaced_by_a_resend_and_the_new_code_works()
    {
        var code = await _host.RegisterAndGetCodeAsync();
        for (var i = 0; i < ActivationCodePolicy.MaxAttempts; i++)
            await _host.VerifyAsync(Email, AuthTestHost.WrongCodeFor(code));

        _host.Clock.Advance(ActivationCodePolicy.ResendCooldown);
        Assert.Equal(ResendStatus.Sent, (await _host.ResendAsync(Email)).Status);
        var fresh = await _host.LatestCodeAsync(Email);

        Assert.Equal(0, (await _host.CodeRowAsync(Email)).Attempts);
        Assert.True((await _host.VerifyAsync(Email, fresh)).Succeeded);
    }

    [Fact]
    public async Task A_code_is_single_use()
    {
        var code = await _host.RegisterAndGetCodeAsync();
        Assert.True((await _host.VerifyAsync(Email, code)).Succeeded);

        var again = await _host.VerifyAsync(Email, code);

        // Le compte est activé : plus rien à activer.
        Assert.Equal(VerifyStatus.NoPendingAccount, again.Status);
    }

    [Fact]
    public async Task A_code_is_valid_until_fifteen_minutes_exclusive()
    {
        var code = await _host.RegisterAndGetCodeAsync();
        _host.Clock.Advance(ActivationCodePolicy.Validity - TimeSpan.FromSeconds(1));

        Assert.True((await _host.VerifyAsync(Email, code)).Succeeded);
    }

    [Fact]
    public async Task A_code_expires_after_fifteen_minutes_and_the_attempt_is_not_counted()
    {
        var code = await _host.RegisterAndGetCodeAsync();
        _host.Clock.Advance(ActivationCodePolicy.Validity);

        var result = await _host.VerifyAsync(Email, code);

        Assert.Equal(VerifyStatus.Expired, result.Status);
        Assert.False(await IsActivatedAsync());
        Assert.Equal(0, (await _host.CodeRowAsync(Email)).Attempts);
    }

    [Fact]
    public async Task A_resend_after_expiry_gives_a_working_code()
    {
        var code = await _host.RegisterAndGetCodeAsync();
        _host.Clock.Advance(TimeSpan.FromMinutes(20));
        Assert.Equal(VerifyStatus.Expired, (await _host.VerifyAsync(Email, code)).Status);

        Assert.Equal(ResendStatus.Sent, (await _host.ResendAsync(Email)).Status);

        Assert.True((await _host.VerifyAsync(Email, await _host.LatestCodeAsync(Email))).Succeeded);
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("12345")]
    [InlineData("1234567")]
    [InlineData("12ab56")]
    public async Task A_malformed_code_is_invalid_without_using_an_attempt(string input)
    {
        await _host.RegisterAndGetCodeAsync();

        var result = await _host.VerifyAsync(Email, input);

        Assert.Equal(VerifyStatus.InvalidCode, result.Status);
        Assert.Equal(ActivationCodePolicy.MaxAttempts, result.AttemptsRemaining);
        Assert.Equal(0, (await _host.CodeRowAsync(Email)).Attempts);
    }

    [Fact]
    public async Task An_unknown_address_has_nothing_to_activate()
    {
        var result = await _host.VerifyAsync("inconnu@example.com", "123456");

        Assert.Equal(VerifyStatus.NoPendingAccount, result.Status);
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    public async Task A_blank_address_has_nothing_to_activate(string email)
    {
        Assert.Equal(VerifyStatus.NoPendingAccount, (await _host.VerifyAsync(email, "123456")).Status);
    }

    [Fact]
    public async Task The_code_of_another_account_cannot_activate_this_one()
    {
        var codeA = await _host.RegisterAndGetCodeAsync("a@example.com", "Boutique A");
        var codeB = await _host.RegisterAndGetCodeAsync("b@example.com", "Boutique B");
        if (codeA == codeB) return; // collision à 1 chance sur un million : le test n'aurait pas de sens

        var result = await _host.VerifyAsync("a@example.com", codeB);

        Assert.Equal(VerifyStatus.InvalidCode, result.Status);
        Assert.False(await IsActivatedAsync("a@example.com"));
        Assert.False(await IsActivatedAsync("b@example.com"));
        // Les essais de A n'ont pas touché le code de B.
        Assert.Equal(0, (await _host.CodeRowAsync("b@example.com")).Attempts);
    }

    [Fact]
    public async Task Activating_one_account_leaves_the_other_tenant_untouched()
    {
        var codeA = await _host.RegisterAndGetCodeAsync("a@example.com", "Boutique A");
        await _host.RegisterAndGetCodeAsync("b@example.com", "Boutique B");

        Assert.True((await _host.VerifyAsync("a@example.com", codeA)).Succeeded);

        Assert.True(await IsActivatedAsync("a@example.com"));
        Assert.False(await IsActivatedAsync("b@example.com"));
        Assert.Null((await _host.CodeRowAsync("b@example.com")).ConsumedAt);
    }

    [Fact]
    public async Task Verification_is_rate_limited_and_a_refused_call_does_not_consume_the_code()
    {
        using var host = new AuthTestHost(limits: o => o.Activate = new() { MaxPerIp = 100, MaxPerEmail = 2, WindowSeconds = 300 });
        var code = await host.RegisterAndGetCodeAsync();
        var wrong = AuthTestHost.WrongCodeFor(code);
        await host.VerifyAsync(Email, wrong);
        await host.VerifyAsync(Email, wrong);

        var refused = await host.VerifyAsync(Email, code); // le bon code, mais trop de tentatives

        Assert.Equal(VerifyStatus.RateLimited, refused.Status);
        Assert.True(refused.RetryAfter > TimeSpan.Zero);
        Assert.False((await host.UserAsync(Email)).EmailConfirmed);
        Assert.Null((await host.CodeRowAsync(Email)).ConsumedAt);

        // Une fois la fenêtre (5 minutes) passée, le bon code fonctionne : il vaut encore 15 minutes, d'où une fenêtre plus courte.
        host.Clock.Advance(TimeSpan.FromSeconds(301));
        Assert.True((await host.VerifyAsync(Email, code)).Succeeded);
    }

    // ───────────── Renvoi ─────────────

    [Fact]
    public async Task Resend_right_after_registration_is_too_soon_with_the_remaining_delay()
    {
        await _host.RegisterAndGetCodeAsync();

        var result = await _host.ResendAsync(Email);

        Assert.Equal(ResendStatus.TooSoon, result.Status);
        Assert.Equal(ActivationCodePolicy.ResendCooldown, result.RetryAfter);
        Assert.Equal(1, await _host.EmailCountAsync(Email));
    }

    [Fact]
    public async Task Resend_after_thirty_seconds_reports_thirty_seconds_left()
    {
        await _host.RegisterAndGetCodeAsync();
        _host.Clock.Advance(TimeSpan.FromSeconds(30));

        var result = await _host.ResendAsync(Email);

        Assert.Equal(ResendStatus.TooSoon, result.Status);
        Assert.Equal(TimeSpan.FromSeconds(30), result.RetryAfter);
    }

    [Fact]
    public async Task Resend_after_sixty_seconds_sends_a_new_code_that_replaces_the_old_one()
    {
        var oldCode = await _host.RegisterAndGetCodeAsync();
        _host.Clock.Advance(ActivationCodePolicy.ResendCooldown);

        var result = await _host.ResendAsync(Email);
        var newCode = await _host.LatestCodeAsync(Email);

        Assert.Equal(ResendStatus.Sent, result.Status);
        Assert.Equal(2, await _host.EmailCountAsync(Email));

        // Toujours une seule ligne : un seul code actif.
        await using var db = _host.Db.CreateContext(null);
        Assert.Equal(1, await db.AuthCodes.CountAsync());
        var row = await _host.CodeRowAsync(Email);
        Assert.Equal(_host.Clock.GetUtcNow(), row.LastSentAt);
        Assert.Equal(_host.Clock.GetUtcNow() + ActivationCodePolicy.Validity, row.ExpiresAt);

        if (oldCode == newCode) return; // collision à 1 chance sur un million
        Assert.Equal(VerifyStatus.InvalidCode, (await _host.VerifyAsync(Email, oldCode)).Status);
        Assert.True((await _host.VerifyAsync(Email, newCode)).Succeeded);
    }

    [Fact]
    public async Task Resend_resets_the_attempts()
    {
        var code = await _host.RegisterAndGetCodeAsync();
        await _host.VerifyAsync(Email, AuthTestHost.WrongCodeFor(code));
        await _host.VerifyAsync(Email, AuthTestHost.WrongCodeFor(code));
        _host.Clock.Advance(ActivationCodePolicy.ResendCooldown);

        await _host.ResendAsync(Email);

        Assert.Equal(0, (await _host.CodeRowAsync(Email)).Attempts);
    }

    [Fact]
    public async Task Resend_for_an_unknown_address_sends_nothing()
    {
        var result = await _host.ResendAsync("inconnu@example.com");

        Assert.Equal(ResendStatus.NoPendingAccount, result.Status);
        Assert.Equal(0, await _host.EmailCountAsync());
    }

    [Fact]
    public async Task Resend_for_an_activated_account_sends_nothing_and_looks_like_an_unknown_one()
    {
        await _host.ActivateAsync();
        var before = await _host.EmailCountAsync();
        _host.Clock.Advance(TimeSpan.FromMinutes(5));

        var result = await _host.ResendAsync(Email);

        Assert.Equal(ResendStatus.NoPendingAccount, result.Status);
        Assert.Equal(before, await _host.EmailCountAsync());
    }

    [Fact]
    public async Task Resend_creates_a_code_when_none_exists_yet()
    {
        await _host.RegisterAndGetCodeAsync();
        await using (var db = _host.Db.CreateContext(null))
        {
            await db.AuthCodes.ExecuteDeleteAsync();
        }

        var result = await _host.ResendAsync(Email);

        Assert.Equal(ResendStatus.Sent, result.Status);
        Assert.True((await _host.VerifyAsync(Email, await _host.LatestCodeAsync(Email))).Succeeded);
    }

    [Fact]
    public async Task Resend_is_rate_limited_per_address()
    {
        using var host = new AuthTestHost(limits: o => o.ResendCode = new() { MaxPerIp = 100, MaxPerEmail = 1, WindowSeconds = 3600 });
        await host.RegisterAndGetCodeAsync();
        host.Clock.Advance(ActivationCodePolicy.ResendCooldown);
        Assert.Equal(ResendStatus.Sent, (await host.ResendAsync(Email)).Status);
        host.Clock.Advance(ActivationCodePolicy.ResendCooldown);

        var refused = await host.ResendAsync(Email);

        Assert.Equal(ResendStatus.RateLimited, refused.Status);
        Assert.True(refused.RetryAfter > TimeSpan.Zero);
        Assert.Equal(2, await host.EmailCountAsync(Email));
    }

    // ───────────── Changement d'adresse ─────────────

    [Fact]
    public async Task Changing_the_address_moves_the_account_and_sends_a_new_code_to_the_new_address()
    {
        var oldCode = await _host.RegisterAndGetCodeAsync();
        var before = await _host.UserAsync(Email);

        // Aucune attente de 60 s : corriger une faute de frappe ne doit pas faire patienter.
        var result = await _host.ChangeEmailAsync(Email, "  nouvelle@example.com ");

        Assert.Equal(ChangeEmailStatus.Changed, result.Status);
        Assert.Equal("nouvelle@example.com", result.NewEmail);

        var after = await _host.UserAsync("nouvelle@example.com");
        Assert.Equal(before.Id, after.Id);
        Assert.Equal("nouvelle@example.com", after.UserName);
        Assert.Equal("NOUVELLE@EXAMPLE.COM", after.NormalizedEmail);
        Assert.Equal("NOUVELLE@EXAMPLE.COM", after.NormalizedUserName);
        Assert.False(after.EmailConfirmed);
        Assert.Equal(before.TenantId, after.TenantId);
        Assert.Equal(before.FullName, after.FullName);

        Assert.Equal(1, await _host.EmailCountAsync(Email));
        Assert.Equal(1, await _host.EmailCountAsync("nouvelle@example.com"));

        // L'ancien code est invalidé ; le nouveau, reçu à la nouvelle adresse, active le compte.
        var newCode = await _host.LatestCodeAsync("nouvelle@example.com");
        if (oldCode != newCode)
            Assert.Equal(VerifyStatus.InvalidCode, (await _host.VerifyAsync("nouvelle@example.com", oldCode)).Status);
        Assert.True((await _host.VerifyAsync("nouvelle@example.com", newCode)).Succeeded);
    }

    [Fact]
    public async Task After_a_change_the_old_address_has_nothing_to_activate()
    {
        var code = await _host.RegisterAndGetCodeAsync();
        await _host.ChangeEmailAsync(Email, "nouvelle@example.com");

        Assert.Equal(VerifyStatus.NoPendingAccount, (await _host.VerifyAsync(Email, code)).Status);
        Assert.Equal(ResendStatus.NoPendingAccount, (await _host.ResendAsync(Email)).Status);
    }

    [Fact]
    public async Task The_address_of_an_activated_account_cannot_be_changed()
    {
        await _host.ActivateAsync();

        var result = await _host.ChangeEmailAsync(Email, "nouvelle@example.com");

        Assert.Equal(ChangeEmailStatus.NoPendingAccount, result.Status);
        Assert.Equal(Email, (await _host.UserAsync(Email)).Email);
        Assert.Equal(1, await _host.EmailCountAsync());
    }

    [Fact]
    public async Task Changing_an_unknown_address_does_nothing()
    {
        var result = await _host.ChangeEmailAsync("inconnu@example.com", "nouvelle@example.com");

        Assert.Equal(ChangeEmailStatus.NoPendingAccount, result.Status);
        Assert.Equal(0, await _host.EmailCountAsync());
    }

    [Fact]
    public async Task The_new_address_must_not_belong_to_an_activated_account()
    {
        await _host.ActivateAsync("autre@example.com", "Autre boutique");
        await _host.RegisterAndGetCodeAsync();

        var result = await _host.ChangeEmailAsync(Email, "autre@example.com");

        Assert.Equal(ChangeEmailStatus.EmailAlreadyUsed, result.Status);
        Assert.Equal(Email, (await _host.UserAsync(Email)).Email);
    }

    [Fact]
    public async Task The_new_address_must_not_belong_to_a_pending_account_either_whatever_the_case()
    {
        await _host.RegisterAndGetCodeAsync("autre@example.com", "Autre boutique");
        await _host.RegisterAndGetCodeAsync();

        var result = await _host.ChangeEmailAsync(Email, "AUTRE@Example.com");

        Assert.Equal(ChangeEmailStatus.EmailAlreadyUsed, result.Status);
        Assert.Equal(Email, (await _host.UserAsync(Email)).Email);
        Assert.Equal(1, await _host.EmailCountAsync(Email));
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("pas-un-email")]
    [InlineData("a b@example.com")]
    [InlineData("Nom <a@example.com>")]
    public async Task An_invalid_new_address_is_refused(string next)
    {
        await _host.RegisterAndGetCodeAsync();

        var result = await _host.ChangeEmailAsync(Email, next);

        Assert.Equal(ChangeEmailStatus.InvalidEmail, result.Status);
        Assert.Equal(Email, (await _host.UserAsync(Email)).Email);
        Assert.Equal(1, await _host.EmailCountAsync());
    }

    [Fact]
    public async Task The_same_address_changes_nothing_and_sends_nothing()
    {
        await _host.RegisterAndGetCodeAsync();

        var result = await _host.ChangeEmailAsync(Email, "AWA@example.com");

        Assert.Equal(ChangeEmailStatus.SameEmail, result.Status);
        Assert.Equal(1, await _host.EmailCountAsync());
    }

    [Fact]
    public async Task Changing_the_address_is_rate_limited()
    {
        using var host = new AuthTestHost(limits: o => o.ResendCode = new() { MaxPerIp = 1, MaxPerEmail = 100, WindowSeconds = 3600 });
        await host.RegisterAndGetCodeAsync();
        Assert.Equal(ChangeEmailStatus.Changed, (await host.ChangeEmailAsync(Email, "x@example.com", "203.0.113.9")).Status);

        var refused = await host.ChangeEmailAsync("x@example.com", "y@example.com", "203.0.113.9");

        Assert.Equal(ChangeEmailStatus.RateLimited, refused.Status);
        Assert.True(refused.RetryAfter > TimeSpan.Zero);
        Assert.Equal("x@example.com", (await host.UserAsync("x@example.com")).Email);
    }
}
