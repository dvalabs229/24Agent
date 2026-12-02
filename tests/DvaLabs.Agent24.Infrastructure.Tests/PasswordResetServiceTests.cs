using System.Security.Claims;
using System.Text.RegularExpressions;
using DvaLabs.Agent24.Application.Abstractions;
using DvaLabs.Agent24.Application.Auth;
using DvaLabs.Agent24.Domain.Entities;
using DvaLabs.Agent24.Infrastructure.Auth;
using DvaLabs.Agent24.Infrastructure.Options;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace DvaLabs.Agent24.Infrastructure.Tests;

/// <summary>Réinitialisation du mot de passe (A4.1) : demande neutre, délai de renvoi, jeton à usage unique, règles de mot de passe, sessions.</summary>
public sealed class PasswordResetServiceTests : IDisposable
{
    private const string Email = "awa@example.com";
    private const string Unknown = "inconnu@example.com";
    private const string NewPassword = "N0uveau!Secret";

    private readonly List<AuthTestHost> _hosts = [];

    public void Dispose()
    {
        foreach (var host in _hosts) host.Dispose();
    }

    private AuthTestHost NewHost(Action<AuthLimitsOptions>? limits = null, Action<IServiceCollection>? configure = null)
    {
        var host = new AuthTestHost(limits, configure: configure);
        _hosts.Add(host);
        return host;
    }

    private static Action<AuthLimitsOptions> ForgotLimit(int perIp, int perEmail) =>
        l => l.ForgotPassword = new AuthLimitPolicy { MaxPerIp = perIp, MaxPerEmail = perEmail, WindowSeconds = 3600 };

    /// <summary>Hôte avec un compte activé et le lien de réinitialisation déjà demandé.</summary>
    private async Task<(AuthTestHost Host, Guid UserId, string Token)> ActivatedWithLinkAsync(Action<IServiceCollection>? configure = null)
    {
        var host = NewHost(configure: configure);
        await host.ActivateAsync();
        Assert.Equal(PasswordResetRequestStatus.Accepted, (await host.RequestResetAsync(Email)).Status);
        var (userId, token) = await host.LatestResetLinkAsync(Email);
        return (host, userId, token);
    }

    // ───────────── Demande : réponse neutre ─────────────

    [Fact]
    public async Task An_activated_account_gets_exactly_one_reset_email_with_a_link_to_the_configured_site()
    {
        var host = NewHost();
        await host.ActivateAsync();
        var user = await host.UserAsync(Email);

        var result = await host.RequestResetAsync(Email);

        Assert.Equal(PasswordResetRequestStatus.Accepted, result.Status);
        Assert.Equal(1, await host.ResetEmailCountAsync(Email));
        var (userId, token) = await host.LatestResetLinkAsync(Email);
        Assert.Equal(user.Id, userId);
        Assert.False(string.IsNullOrWhiteSpace(token));
        var mail = await host.LatestResetMailAsync(Email);
        Assert.Contains($"{AuthTestHost.PublicBaseUrl}/reset-password?uid=", mail.TextBody);
    }

    [Fact]
    public async Task The_subject_never_contains_the_link_or_the_token()
    {
        var host = NewHost();
        await host.ActivateAsync();
        await host.RequestResetAsync(Email);
        var (_, token) = await host.LatestResetLinkAsync(Email);

        var mail = await host.LatestResetMailAsync(Email);

        Assert.DoesNotContain(token, mail.Subject);
        Assert.DoesNotContain("reset-password", mail.Subject);
        Assert.DoesNotContain("http", mail.Subject);
    }

    [Fact]
    public async Task An_unknown_address_gets_exactly_the_same_result_as_a_known_one_and_nothing_is_sent()
    {
        var host = NewHost();
        await host.ActivateAsync();
        var before = await host.EmailCountAsync();

        var known = await host.RequestResetAsync(Email);
        var unknown = await host.RequestResetAsync(Unknown);

        Assert.Equal(known, unknown);
        Assert.Equal(PasswordResetRequestStatus.Accepted, unknown.Status);
        Assert.Equal(before + 1, await host.EmailCountAsync()); // un seul e-mail : celui du compte connu
        Assert.Equal(0, await host.EmailCountAsync(Unknown));
    }

    [Fact]
    public async Task A_non_activated_account_gets_nothing_and_the_same_result()
    {
        var host = NewHost();
        var registered = await host.RegisterAsync();
        Assert.True(registered.Succeeded);
        var before = await host.EmailCountAsync(); // l'e-mail du code d'activation

        var result = await host.RequestResetAsync(Email);

        Assert.Equal(PasswordResetRequestResult.Neutral(), result);
        Assert.Equal(before, await host.EmailCountAsync());
        Assert.Equal(0, await host.ResetEmailCountAsync(Email));
    }

    [Fact]
    public async Task The_address_is_matched_ignoring_case_and_surrounding_spaces()
    {
        var host = NewHost();
        await host.ActivateAsync();

        var result = await host.RequestResetAsync("  AWA@Example.COM ");

        Assert.Equal(PasswordResetRequestStatus.Accepted, result.Status);
        Assert.Equal(1, await host.ResetEmailCountAsync(Email)); // envoyé à l'adresse enregistrée
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("pas-une-adresse")]
    [InlineData("a b@example.com")]
    [InlineData("Awa <awa@example.com>")]
    public async Task A_malformed_address_is_reported_as_such_and_sends_nothing(string address)
    {
        var host = NewHost();
        await host.ActivateAsync();
        var before = await host.EmailCountAsync();

        var result = await host.RequestResetAsync(address);

        Assert.Equal(PasswordResetRequestStatus.InvalidEmail, result.Status);
        Assert.Equal(before, await host.EmailCountAsync());
        Assert.Equal(0, await host.ThrottleCountAsync()); // une saisie invalide ne prend pas de créneau
    }

    [Fact]
    public async Task A_missing_site_address_is_a_deployment_error_for_every_address_not_only_for_existing_accounts()
    {
        var host = NewHost(configure: s => s.Configure<AuthOptions>(o => o.PublicBaseUrl = string.Empty));
        await host.ActivateAsync();

        await Assert.ThrowsAsync<InvalidOperationException>(() => host.RequestResetAsync(Email));
        await Assert.ThrowsAsync<InvalidOperationException>(() => host.RequestResetAsync(Unknown));
        Assert.Equal(0, await host.ResetEmailCountAsync(Email));
    }

    [Fact]
    public async Task The_link_is_built_from_the_configured_site_address_including_a_path_prefix()
    {
        var host = NewHost(configure: s => s.Configure<AuthOptions>(o => o.PublicBaseUrl = "https://exemple.org/console/"));
        await host.ActivateAsync();

        await host.RequestResetAsync(Email);

        var mail = await host.LatestResetMailAsync(Email);
        Assert.Matches(@"https://exemple\.org/console/reset-password\?uid=[0-9a-f]{32}&token=\S+", mail.TextBody!);
    }

    // ───────────── Demande : délai de renvoi ─────────────

    [Fact]
    public async Task A_second_request_within_60_seconds_is_refused_with_the_time_to_wait_and_sends_nothing()
    {
        var host = NewHost();
        await host.ActivateAsync();
        await host.RequestResetAsync(Email);

        var again = await host.RequestResetAsync(Email);

        Assert.Equal(PasswordResetRequestStatus.TooSoon, again.Status);
        Assert.Equal(PasswordResetPolicy.ResendCooldown, again.RetryAfter);
        Assert.Equal(1, await host.ResetEmailCountAsync(Email));
    }

    [Fact]
    public async Task The_time_to_wait_shrinks_and_a_request_after_60_seconds_sends_a_new_link()
    {
        var host = NewHost();
        await host.ActivateAsync();
        await host.RequestResetAsync(Email);

        host.Clock.Advance(TimeSpan.FromSeconds(45));
        var tooSoon = await host.RequestResetAsync(Email);
        Assert.Equal(PasswordResetRequestStatus.TooSoon, tooSoon.Status);
        Assert.Equal(TimeSpan.FromSeconds(15), tooSoon.RetryAfter);

        host.Clock.Advance(TimeSpan.FromSeconds(15)); // 60 s en tout
        var allowed = await host.RequestResetAsync(Email);

        Assert.Equal(PasswordResetRequestStatus.Accepted, allowed.Status);
        Assert.Equal(2, await host.ResetEmailCountAsync(Email));
    }

    [Fact]
    public async Task The_delay_applies_to_an_unknown_address_exactly_like_a_known_one()
    {
        var host = NewHost();
        await host.ActivateAsync();

        var knownFirst = await host.RequestResetAsync(Email);
        var knownSecond = await host.RequestResetAsync(Email);
        var unknownFirst = await host.RequestResetAsync(Unknown);
        var unknownSecond = await host.RequestResetAsync(Unknown);

        Assert.Equal(knownFirst, unknownFirst);
        Assert.Equal(knownSecond, unknownSecond);
        Assert.Equal(PasswordResetRequestStatus.TooSoon, unknownSecond.Status);
    }

    [Fact]
    public async Task The_delay_is_shared_by_every_spelling_of_the_same_address()
    {
        var host = NewHost();

        await host.RequestResetAsync(Unknown);
        var again = await host.RequestResetAsync("  INCONNU@Example.com ");

        Assert.Equal(PasswordResetRequestStatus.TooSoon, again.Status);
        Assert.Equal(1, await host.ThrottleCountAsync());
    }

    [Fact]
    public async Task The_delay_is_tracked_by_a_keyed_hash_of_the_address_never_by_account_nor_in_clear()
    {
        var host = NewHost();
        await host.ActivateAsync();
        await host.RequestResetAsync(Email);
        await host.RequestResetAsync(Unknown); // une adresse sans compte a sa ligne, comme les autres

        var rows = await host.ThrottleRowsAsync();

        Assert.Equal(2, rows.Count);
        Assert.All(rows, r => Assert.Equal(64, r.AddressHash.Length));
        Assert.DoesNotContain(rows, r => r.AddressHash.Contains("awa", StringComparison.OrdinalIgnoreCase));
        var expected = host.Provider.GetRequiredService<CodeHasher>().HashAddress("AWA@EXAMPLE.COM");
        Assert.Contains(rows, r => r.AddressHash == expected);
    }

    [Fact]
    public async Task Stale_delay_rows_are_purged_by_the_next_request()
    {
        var host = NewHost();
        await host.RequestResetAsync("ancienne@example.com");
        host.Clock.Advance(TimeSpan.FromHours(2));

        await host.RequestResetAsync("recente@example.com");

        var rows = await host.ThrottleRowsAsync();
        var kept = Assert.Single(rows);
        Assert.Equal(host.Provider.GetRequiredService<CodeHasher>().HashAddress("RECENTE@EXAMPLE.COM"), kept.AddressHash);
    }

    // ───────────── Demande : limiteur ─────────────

    [Fact]
    public async Task The_per_address_limit_applies_and_a_refused_request_takes_no_delay_slot()
    {
        var host = NewHost(ForgotLimit(perIp: 1000, perEmail: 2));
        await host.ActivateAsync();
        await host.RequestResetAsync(Email);
        host.Clock.Advance(TimeSpan.FromSeconds(61));
        await host.RequestResetAsync(Email);
        host.Clock.Advance(TimeSpan.FromSeconds(61));

        var limited = await host.RequestResetAsync(Email);

        Assert.Equal(PasswordResetRequestStatus.RateLimited, limited.Status);
        Assert.True(limited.RetryAfter > TimeSpan.Zero);
        Assert.Equal(2, await host.ResetEmailCountAsync(Email));
        // Le refus du limiteur n'a pas touché au délai : la dernière ligne date de la 2e demande, il y a 61 s.
        Assert.Equal(TimeSpan.Zero, (await host.ThrottleRowsAsync()).Single().RemainingCooldown(host.Clock.GetUtcNow(), PasswordResetPolicy.ResendCooldown));
    }

    [Fact]
    public async Task The_limit_is_the_same_for_a_known_and_an_unknown_address()
    {
        var host = NewHost(ForgotLimit(perIp: 1000, perEmail: 1));
        await host.ActivateAsync();

        await host.RequestResetAsync(Email);
        await host.RequestResetAsync(Unknown);
        host.Clock.Advance(TimeSpan.FromSeconds(61));
        var known = await host.RequestResetAsync(Email);
        var unknown = await host.RequestResetAsync(Unknown);

        Assert.Equal(PasswordResetRequestStatus.RateLimited, known.Status);
        Assert.Equal(PasswordResetRequestStatus.RateLimited, unknown.Status);
        Assert.Equal(known.RetryAfter, unknown.RetryAfter);
    }

    [Fact]
    public async Task The_per_ip_limit_applies_across_addresses_but_not_across_ips()
    {
        var host = NewHost(ForgotLimit(perIp: 1, perEmail: 1000));

        var first = await host.RequestResetAsync("a@example.com", "203.0.113.7");
        var second = await host.RequestResetAsync("b@example.com", "203.0.113.7");
        var otherIp = await host.RequestResetAsync("c@example.com", "203.0.113.8");

        Assert.Equal(PasswordResetRequestStatus.Accepted, first.Status);
        Assert.Equal(PasswordResetRequestStatus.RateLimited, second.Status);
        Assert.Equal(PasswordResetRequestStatus.Accepted, otherIp.Status);
    }

    // ───────────── Validation du jeton (sans consommation) ─────────────

    [Fact]
    public async Task A_fresh_link_is_valid_and_checking_it_does_not_consume_it()
    {
        var (host, userId, token) = await ActivatedWithLinkAsync();

        Assert.True(await host.ValidateResetTokenAsync(userId, token));
        Assert.True(await host.ValidateResetTokenAsync(userId, token));

        var reset = await host.ResetPasswordAsync(userId, token, NewPassword);
        Assert.True(reset.Succeeded);
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("pas-un-jeton")]
    [InlineData("AAAA")]
    public async Task Garbage_tokens_are_invalid(string token)
    {
        var (host, userId, _) = await ActivatedWithLinkAsync();

        Assert.False(await host.ValidateResetTokenAsync(userId, token));
    }

    [Fact]
    public async Task An_oversized_token_is_refused_without_being_decoded()
    {
        var (host, userId, _) = await ActivatedWithLinkAsync();

        Assert.False(await host.ValidateResetTokenAsync(userId, new string('A', 100_000)));
    }

    [Fact]
    public async Task A_tampered_token_is_invalid()
    {
        var (host, userId, token) = await ActivatedWithLinkAsync();
        var tampered = token[..^4] + (token.EndsWith("AAAA", StringComparison.Ordinal) ? "BBBB" : "AAAA");

        Assert.False(await host.ValidateResetTokenAsync(userId, tampered));
        Assert.True(await host.ValidateResetTokenAsync(userId, token)); // l'original reste valable
    }

    [Fact]
    public async Task An_unknown_or_empty_user_id_is_invalid()
    {
        var (host, _, token) = await ActivatedWithLinkAsync();

        Assert.False(await host.ValidateResetTokenAsync(Guid.NewGuid(), token));
        Assert.False(await host.ValidateResetTokenAsync(Guid.Empty, token));
    }

    [Fact]
    public async Task A_token_is_bound_to_its_user_and_cannot_reset_another_account()
    {
        var (host, _, tokenOfAwa) = await ActivatedWithLinkAsync();
        await host.ActivateAsync("moussa@example.com", "Garage Moussa");
        var moussa = await host.UserAsync("moussa@example.com");

        Assert.False(await host.ValidateResetTokenAsync(moussa.Id, tokenOfAwa));
        var reset = await host.ResetPasswordAsync(moussa.Id, tokenOfAwa, NewPassword);
        Assert.Equal(PasswordResetStatus.InvalidToken, reset.Status);
        Assert.Equal(LoginOutcome.Succeeded, (await host.LoginAsync("moussa@example.com", AuthTestHost.StrongPassword)).Outcome);
    }

    [Fact]
    public async Task A_token_issued_for_another_purpose_is_invalid()
    {
        var host = NewHost();
        await host.ActivateAsync();
        var user = await host.UserAsync(Email);
        var otherPurpose = await host.RunAsync(async sp =>
        {
            var users = sp.GetRequiredService<UserManager<ApplicationUser>>();
            var entity = await users.FindByIdAsync(user.Id.ToString());
            return await users.GenerateUserTokenAsync(entity!, AuthSetup.PasswordResetTokenProviderName, "EmailConfirmation");
        });

        Assert.False(await host.ValidateResetTokenAsync(user.Id, otherPurpose));
    }

    [Fact]
    public async Task An_expired_link_is_invalid_and_cannot_reset_the_password()
    {
        // Durée de vie négative : le jeton est périmé dès sa création (Identity compare à l'horloge système, pas à celle des tests).
        var (host, userId, token) = await ActivatedWithLinkAsync(
            s => s.Configure<PasswordResetTokenProviderOptions>(o => o.TokenLifespan = TimeSpan.FromSeconds(-1)));

        Assert.False(await host.ValidateResetTokenAsync(userId, token));
        var reset = await host.ResetPasswordAsync(userId, token, NewPassword);

        Assert.Equal(PasswordResetStatus.InvalidToken, reset.Status);
        Assert.Equal(LoginOutcome.Succeeded, (await host.LoginAsync(Email, AuthTestHost.StrongPassword)).Outcome);
    }

    [Fact]
    public async Task A_non_activated_account_cannot_be_reset_even_with_a_genuine_token()
    {
        var host = NewHost();
        Assert.True((await host.RegisterAsync()).Succeeded);
        var user = await host.UserAsync(Email);
        var token = await host.RunAsync(async sp =>
        {
            var users = sp.GetRequiredService<UserManager<ApplicationUser>>();
            return await users.GeneratePasswordResetTokenAsync((await users.FindByIdAsync(user.Id.ToString()))!);
        });

        Assert.False(await host.ValidateResetTokenAsync(user.Id, token));
        Assert.Equal(PasswordResetStatus.InvalidToken, (await host.ResetPasswordAsync(user.Id, token, NewPassword)).Status);
    }

    // ───────────── Adresse du compte pour un lien valide (écran « Nouveau mot de passe », A4.2b) ─────────────

    [Fact]
    public async Task A_fresh_link_gives_the_account_address_and_looking_it_up_does_not_consume_the_link()
    {
        var (host, userId, token) = await ActivatedWithLinkAsync();

        Assert.Equal(Email, await host.FindResetEmailAsync(userId, token));
        Assert.Equal(Email, await host.FindResetEmailAsync(userId, token));

        Assert.True((await host.ResetPasswordAsync(userId, token, NewPassword)).Succeeded);
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("pas-un-jeton")]
    [InlineData("AAAA")]
    public async Task Garbage_tokens_give_no_address(string token)
    {
        var (host, userId, _) = await ActivatedWithLinkAsync();

        Assert.Null(await host.FindResetEmailAsync(userId, token));
    }

    [Fact]
    public async Task A_tampered_oversized_or_foreign_token_gives_no_address()
    {
        var (host, userId, token) = await ActivatedWithLinkAsync();
        var tampered = token[..^4] + (token.EndsWith("AAAA", StringComparison.Ordinal) ? "BBBB" : "AAAA");
        await host.ActivateAsync("moussa@example.com", "Garage Moussa");
        var moussa = await host.UserAsync("moussa@example.com");

        Assert.Null(await host.FindResetEmailAsync(userId, tampered));
        Assert.Null(await host.FindResetEmailAsync(userId, new string('A', 100_000)));
        Assert.Null(await host.FindResetEmailAsync(moussa.Id, token)); // jeton lié à son compte : l'adresse d'un autre reste cachée
        Assert.Equal(Email, await host.FindResetEmailAsync(userId, token));
    }

    [Fact]
    public async Task An_unknown_or_empty_user_id_gives_no_address()
    {
        var (host, _, token) = await ActivatedWithLinkAsync();

        Assert.Null(await host.FindResetEmailAsync(Guid.NewGuid(), token));
        Assert.Null(await host.FindResetEmailAsync(Guid.Empty, token));
    }

    [Fact]
    public async Task An_expired_link_gives_no_address()
    {
        var (host, userId, token) = await ActivatedWithLinkAsync(
            s => s.Configure<PasswordResetTokenProviderOptions>(o => o.TokenLifespan = TimeSpan.FromSeconds(-1)));

        Assert.Null(await host.FindResetEmailAsync(userId, token));
    }

    [Fact]
    public async Task A_link_already_used_gives_no_address()
    {
        var (host, userId, token) = await ActivatedWithLinkAsync();
        Assert.True((await host.ResetPasswordAsync(userId, token, NewPassword)).Succeeded);

        Assert.Null(await host.FindResetEmailAsync(userId, token));
    }

    [Fact]
    public async Task A_non_activated_account_gives_no_address_even_with_a_genuine_token()
    {
        var host = NewHost();
        Assert.True((await host.RegisterAsync()).Succeeded);
        var user = await host.UserAsync(Email);
        var token = await host.RunAsync(async sp =>
        {
            var users = sp.GetRequiredService<UserManager<ApplicationUser>>();
            return await users.GeneratePasswordResetTokenAsync((await users.FindByIdAsync(user.Id.ToString()))!);
        });

        Assert.Null(await host.FindResetEmailAsync(user.Id, token));
    }

    // ───────────── Réinitialisation ─────────────

    [Fact]
    public async Task A_valid_link_and_a_compliant_password_change_the_password()
    {
        var (host, userId, token) = await ActivatedWithLinkAsync();

        var result = await host.ResetPasswordAsync(userId, token, NewPassword);

        Assert.Equal(PasswordResetStatus.Succeeded, result.Status);
        Assert.True(result.Succeeded);
        Assert.Empty(result.Errors);
        var (outcome, cookie) = await host.LoginAsync(Email, NewPassword);
        Assert.Equal(LoginOutcome.Succeeded, outcome);
        Assert.Contains("agent24.auth", cookie);
    }

    [Fact]
    public async Task The_old_password_is_invalid_afterwards()
    {
        var (host, userId, token) = await ActivatedWithLinkAsync();

        await host.ResetPasswordAsync(userId, token, NewPassword);

        var (outcome, cookie) = await host.LoginAsync(Email, AuthTestHost.StrongPassword);
        Assert.Equal(LoginOutcome.InvalidCredentials, outcome);
        Assert.DoesNotContain("agent24.auth", cookie);
    }

    [Fact]
    public async Task A_link_can_be_used_only_once()
    {
        var (host, userId, token) = await ActivatedWithLinkAsync();
        Assert.True((await host.ResetPasswordAsync(userId, token, NewPassword)).Succeeded);

        Assert.False(await host.ValidateResetTokenAsync(userId, token));
        var second = await host.ResetPasswordAsync(userId, token, "Aut4e!Motdepasse");

        Assert.Equal(PasswordResetStatus.InvalidToken, second.Status);
        // Le premier mot de passe reste en place : la seconde tentative n'a rien changé.
        Assert.Equal(LoginOutcome.Succeeded, (await host.LoginAsync(Email, NewPassword)).Outcome);
        Assert.Equal(LoginOutcome.InvalidCredentials, (await host.LoginAsync(Email, "Aut4e!Motdepasse")).Outcome);
    }

    [Fact]
    public async Task An_older_link_stops_working_once_another_one_has_been_used()
    {
        var (host, userId, firstToken) = await ActivatedWithLinkAsync();
        host.Clock.Advance(TimeSpan.FromSeconds(61));
        await host.RequestResetAsync(Email);
        var (_, secondToken) = await host.LatestResetLinkAsync(Email);
        Assert.NotEqual(firstToken, secondToken);

        Assert.True((await host.ResetPasswordAsync(userId, secondToken, NewPassword)).Succeeded);

        Assert.False(await host.ValidateResetTokenAsync(userId, firstToken));
    }

    [Fact]
    public async Task A_successful_reset_renews_the_security_stamp_and_invalidates_existing_sessions()
    {
        var (host, userId, token) = await ActivatedWithLinkAsync();
        var session = await host.OpenSessionPrincipalAsync(Email);
        var stampBefore = (await host.UserAsync(Email)).SecurityStamp;
        Assert.True(await host.SessionIsValidAsync(session)); // contrôle : la session est bonne avant

        await host.ResetPasswordAsync(userId, token, NewPassword);

        Assert.NotEqual(stampBefore, (await host.UserAsync(Email)).SecurityStamp);
        Assert.False(await host.SessionIsValidAsync(session));
    }

    [Fact]
    public async Task A_successful_reset_enqueues_one_password_changed_notification_to_the_account_address()
    {
        var (host, userId, token) = await ActivatedWithLinkAsync();
        Assert.Equal(0, await host.PasswordChangedEmailCountAsync(Email));

        await host.ResetPasswordAsync(userId, token, NewPassword);

        Assert.Equal(1, await host.PasswordChangedEmailCountAsync(Email));
    }

    [Fact]
    public async Task The_notification_contains_neither_the_new_password_nor_the_token()
    {
        var (host, userId, token) = await ActivatedWithLinkAsync();
        await host.ResetPasswordAsync(userId, token, NewPassword);

        var mail = await host.LatestMailAsync(Email, "a été modifié");

        Assert.DoesNotContain(NewPassword, mail.TextBody!);
        Assert.DoesNotContain(NewPassword, mail.HtmlBody!);
        Assert.DoesNotContain(token, mail.TextBody!);
    }

    [Fact]
    public async Task A_reset_lifts_a_lockout_caused_by_failed_attempts()
    {
        var (host, userId, token) = await ActivatedWithLinkAsync();
        LoginOutcome last = default;
        for (var attempt = 0; attempt < 5; attempt++)
            last = (await host.LoginAsync(Email, "Mauvais-mot-de-passe-1!")).Outcome;
        Assert.Equal(LoginOutcome.LockedOut, last);

        await host.ResetPasswordAsync(userId, token, NewPassword);

        Assert.Equal(LoginOutcome.Succeeded, (await host.LoginAsync(Email, NewPassword)).Outcome);
    }

    // ───────────── Réinitialisation : échecs ─────────────

    [Theory]
    [InlineData("a1!xxxx", PasswordViolation.TooShort)]
    [InlineData("40291!73", PasswordViolation.MissingLetter)]
    [InlineData("Zebra!Lionel", PasswordViolation.MissingDigit)]
    [InlineData("Zebra1Lionel", PasswordViolation.MissingSymbol)]
    [InlineData("Qwerty!2", PasswordViolation.TooCommon)]
    public async Task A_password_breaking_the_policy_is_rejected_with_the_french_messages_and_the_link_stays_usable(
        string password, PasswordViolation expected)
    {
        var (host, userId, token) = await ActivatedWithLinkAsync();

        var result = await host.ResetPasswordAsync(userId, token, password);

        Assert.Equal(PasswordResetStatus.PasswordRejected, result.Status);
        Assert.False(result.Succeeded);
        Assert.Contains(PasswordRules.Describe(expected), result.Errors);
        // Rien n'a changé : ancien mot de passe valable, lien non consommé, aucune notification.
        Assert.Equal(LoginOutcome.Succeeded, (await host.LoginAsync(Email, AuthTestHost.StrongPassword)).Outcome);
        Assert.True(await host.ValidateResetTokenAsync(userId, token));
        Assert.Equal(0, await host.PasswordChangedEmailCountAsync(Email));
    }

    [Fact]
    public async Task A_password_longer_than_128_characters_is_rejected()
    {
        var (host, userId, token) = await ActivatedWithLinkAsync();

        var result = await host.ResetPasswordAsync(userId, token, "a1!" + new string('x', 200));

        Assert.Equal(PasswordResetStatus.PasswordRejected, result.Status);
        Assert.Contains(PasswordRules.Describe(PasswordViolation.TooLong), result.Errors);
    }

    [Fact]
    public async Task After_a_rejected_password_the_same_link_works_with_a_compliant_one()
    {
        var (host, userId, token) = await ActivatedWithLinkAsync();
        await host.ResetPasswordAsync(userId, token, "court");

        var retry = await host.ResetPasswordAsync(userId, token, NewPassword);

        Assert.True(retry.Succeeded);
        Assert.Equal(LoginOutcome.Succeeded, (await host.LoginAsync(Email, NewPassword)).Outcome);
    }

    [Fact]
    public async Task An_invalid_link_with_a_weak_password_reports_the_link_not_the_password_rules()
    {
        var (host, userId, _) = await ActivatedWithLinkAsync();

        var result = await host.ResetPasswordAsync(userId, "pas-un-jeton", "court");

        Assert.Equal(PasswordResetStatus.InvalidToken, result.Status);
        Assert.Empty(result.Errors);
    }

    [Fact]
    public async Task A_failed_reset_sends_no_notification_and_keeps_the_old_password()
    {
        var (host, userId, _) = await ActivatedWithLinkAsync();

        var result = await host.ResetPasswordAsync(userId, "pas-un-jeton", NewPassword);

        Assert.Equal(PasswordResetStatus.InvalidToken, result.Status);
        Assert.Equal(0, await host.PasswordChangedEmailCountAsync(Email));
        Assert.Equal(LoginOutcome.Succeeded, (await host.LoginAsync(Email, AuthTestHost.StrongPassword)).Outcome);
    }
}
