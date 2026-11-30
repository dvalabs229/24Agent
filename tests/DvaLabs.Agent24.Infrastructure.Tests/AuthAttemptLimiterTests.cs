using DvaLabs.Agent24.Application.Abstractions;
using DvaLabs.Agent24.Infrastructure.Auth;
using DvaLabs.Agent24.Infrastructure.Options;
using Microsoft.Extensions.Configuration;
using MsOptions = Microsoft.Extensions.Options.Options;

namespace DvaLabs.Agent24.Infrastructure.Tests;

public class AuthAttemptLimiterTests
{
    private static readonly DateTimeOffset T0 = new(2026, 11, 30, 10, 0, 0, TimeSpan.Zero);
    private const string Ip1 = "203.0.113.10";
    private const string Ip2 = "203.0.113.11";

    /// <summary>Connexion : 3 par IP, 2 par e-mail, sur 60 s. Inscription : 1 par IP (pour vérifier une politique par action).</summary>
    private static AuthAttemptLimiter Create(ManualTimeProvider clock, Action<AuthLimitsOptions>? configure = null)
    {
        var options = new AuthLimitsOptions
        {
            Login = new AuthLimitPolicy { MaxPerIp = 3, MaxPerEmail = 2, WindowSeconds = 60 },
            Register = new AuthLimitPolicy { MaxPerIp = 1, MaxPerEmail = 1, WindowSeconds = 60 },
        };
        configure?.Invoke(options);
        return new AuthAttemptLimiter(MsOptions.Create(options), clock);
    }

    [Fact]
    public void Attempts_are_allowed_up_to_the_ip_threshold_then_refused()
    {
        var clock = new ManualTimeProvider(T0);
        var limiter = Create(clock);

        // Des e-mails différents : seul le seuil par IP (3) joue.
        Assert.True(limiter.TryAcquire(AuthAction.Login, Ip1, "a1@example.com").Allowed);
        Assert.True(limiter.TryAcquire(AuthAction.Login, Ip1, "a2@example.com").Allowed);
        Assert.True(limiter.TryAcquire(AuthAction.Login, Ip1, "a3@example.com").Allowed);

        var refused = limiter.TryAcquire(AuthAction.Login, Ip1, "a4@example.com");
        Assert.False(refused.Allowed);
        Assert.Equal(TimeSpan.FromSeconds(60), refused.RetryAfter);
    }

    [Fact]
    public void Attempts_are_allowed_up_to_the_email_threshold_then_refused_whatever_the_ip()
    {
        var clock = new ManualTimeProvider(T0);
        var limiter = Create(clock);

        // Même e-mail depuis des IP différentes : seul le seuil par e-mail (2) joue.
        Assert.True(limiter.TryAcquire(AuthAction.Login, "203.0.113.20", "awa@example.com").Allowed);
        Assert.True(limiter.TryAcquire(AuthAction.Login, "203.0.113.21", "awa@example.com").Allowed);
        Assert.False(limiter.TryAcquire(AuthAction.Login, "203.0.113.22", "awa@example.com").Allowed);
    }

    [Fact]
    public void The_email_is_normalized_before_hashing()
    {
        var clock = new ManualTimeProvider(T0);
        var limiter = Create(clock);

        Assert.True(limiter.TryAcquire(AuthAction.Login, Ip1, "Awa@Example.com").Allowed);
        Assert.True(limiter.TryAcquire(AuthAction.Login, Ip2, "  awa@example.com ").Allowed);
        // Troisième écriture de la même adresse : refusée, la casse et les espaces ne contournent pas la limite.
        Assert.False(limiter.TryAcquire(AuthAction.Login, "203.0.113.12", "AWA@EXAMPLE.COM").Allowed);
    }

    [Fact]
    public void The_window_slides_instead_of_resetting_all_at_once()
    {
        var clock = new ManualTimeProvider(T0);
        var limiter = Create(clock);

        Assert.True(limiter.TryAcquire(AuthAction.Login, Ip1, "b1@example.com").Allowed);   // t = 0
        clock.Advance(TimeSpan.FromSeconds(20));
        Assert.True(limiter.TryAcquire(AuthAction.Login, Ip1, "b2@example.com").Allowed);   // t = 20
        clock.Advance(TimeSpan.FromSeconds(20));
        Assert.True(limiter.TryAcquire(AuthAction.Login, Ip1, "b3@example.com").Allowed);   // t = 40

        clock.Advance(TimeSpan.FromSeconds(10));                                             // t = 50
        var refused = limiter.TryAcquire(AuthAction.Login, Ip1, "b4@example.com");
        Assert.False(refused.Allowed);
        // La plus ancienne tentative (t = 0) sort de la fenêtre à t = 60.
        Assert.Equal(TimeSpan.FromSeconds(10), refused.RetryAfter);

        clock.Advance(TimeSpan.FromSeconds(11));                                             // t = 61 : seule t = 0 a expiré
        Assert.True(limiter.TryAcquire(AuthAction.Login, Ip1, "b5@example.com").Allowed);
        Assert.False(limiter.TryAcquire(AuthAction.Login, Ip1, "b6@example.com").Allowed);   // t = 20, 40, 61 : plein
    }

    [Fact]
    public void Everything_is_allowed_again_once_the_whole_window_has_elapsed()
    {
        var clock = new ManualTimeProvider(T0);
        var limiter = Create(clock);

        for (var i = 0; i < 3; i++)
            Assert.True(limiter.TryAcquire(AuthAction.Login, Ip1, $"c{i}@example.com").Allowed);
        Assert.False(limiter.TryAcquire(AuthAction.Login, Ip1, "c9@example.com").Allowed);

        clock.Advance(TimeSpan.FromSeconds(60));

        for (var i = 0; i < 3; i++)
            Assert.True(limiter.TryAcquire(AuthAction.Login, Ip1, $"d{i}@example.com").Allowed);
    }

    [Fact]
    public void A_refused_attempt_consumes_nothing_on_the_other_key()
    {
        var clock = new ManualTimeProvider(T0);
        var limiter = Create(clock);

        // IP : 2 sur 3 utilisés ; e-mail x : 2 sur 2 utilisés.
        Assert.True(limiter.TryAcquire(AuthAction.Login, Ip1, "x@example.com").Allowed);
        Assert.True(limiter.TryAcquire(AuthAction.Login, Ip1, "x@example.com").Allowed);

        // Refusée à cause de l'e-mail : le compteur de l'IP ne doit pas bouger.
        Assert.False(limiter.TryAcquire(AuthAction.Login, Ip1, "x@example.com").Allowed);

        // S'il avait bougé (3 sur 3), cette tentative d'une autre adresse serait refusée.
        Assert.True(limiter.TryAcquire(AuthAction.Login, Ip1, "y@example.com").Allowed);
        Assert.False(limiter.TryAcquire(AuthAction.Login, Ip1, "z@example.com").Allowed);
    }

    [Fact]
    public void Refused_attempts_do_not_extend_the_block()
    {
        var clock = new ManualTimeProvider(T0);
        var limiter = Create(clock);

        for (var i = 0; i < 3; i++)
            Assert.True(limiter.TryAcquire(AuthAction.Login, Ip1, $"e{i}@example.com").Allowed);

        // Un acharnement pendant la minute ne repousse pas la fin du blocage.
        for (var i = 0; i < 10; i++)
        {
            clock.Advance(TimeSpan.FromSeconds(5));
            Assert.False(limiter.TryAcquire(AuthAction.Login, Ip1, "f@example.com").Allowed);
        }

        clock.Advance(TimeSpan.FromSeconds(10)); // t = 60
        Assert.True(limiter.TryAcquire(AuthAction.Login, Ip1, "g@example.com").Allowed);
    }

    [Fact]
    public void Keys_are_independent_between_ips()
    {
        var clock = new ManualTimeProvider(T0);
        var limiter = Create(clock);

        for (var i = 0; i < 3; i++)
            Assert.True(limiter.TryAcquire(AuthAction.Login, Ip1, $"h{i}@example.com").Allowed);
        Assert.False(limiter.TryAcquire(AuthAction.Login, Ip1, "h9@example.com").Allowed);

        Assert.True(limiter.TryAcquire(AuthAction.Login, Ip2, "h9@example.com").Allowed);
    }

    [Fact]
    public void Keys_are_independent_between_emails()
    {
        var clock = new ManualTimeProvider(T0);
        var limiter = Create(clock, o => o.Login = new AuthLimitPolicy { MaxPerIp = 100, MaxPerEmail = 1, WindowSeconds = 60 });

        Assert.True(limiter.TryAcquire(AuthAction.Login, Ip1, "k1@example.com").Allowed);
        Assert.False(limiter.TryAcquire(AuthAction.Login, Ip1, "k1@example.com").Allowed);
        Assert.True(limiter.TryAcquire(AuthAction.Login, Ip1, "k2@example.com").Allowed);
    }

    [Fact]
    public void Keys_are_independent_between_actions()
    {
        var clock = new ManualTimeProvider(T0);
        var limiter = Create(clock);

        // Connexion épuisée pour cette IP et cet e-mail.
        Assert.True(limiter.TryAcquire(AuthAction.Login, Ip1, "m@example.com").Allowed);
        Assert.True(limiter.TryAcquire(AuthAction.Login, Ip1, "m@example.com").Allowed);
        Assert.False(limiter.TryAcquire(AuthAction.Login, Ip1, "m@example.com").Allowed);

        // Les autres actions ont leurs propres compteurs.
        Assert.True(limiter.TryAcquire(AuthAction.Register, Ip1, "m@example.com").Allowed);
        Assert.True(limiter.TryAcquire(AuthAction.ForgotPassword, Ip1, "m@example.com").Allowed);
    }

    [Fact]
    public void Each_action_uses_its_own_policy()
    {
        var clock = new ManualTimeProvider(T0);
        var limiter = Create(clock);

        // Inscription : 1 seule tentative par IP ; connexion : 3.
        Assert.True(limiter.TryAcquire(AuthAction.Register, Ip1, "n1@example.com").Allowed);
        Assert.False(limiter.TryAcquire(AuthAction.Register, Ip1, "n2@example.com").Allowed);
        Assert.True(limiter.TryAcquire(AuthAction.Login, Ip1, "n2@example.com").Allowed);
    }

    [Theory]
    [InlineData(AuthAction.Login)]
    [InlineData(AuthAction.Register)]
    [InlineData(AuthAction.Activate)]
    [InlineData(AuthAction.ResendCode)]
    [InlineData(AuthAction.ForgotPassword)]
    public void Every_action_has_a_working_policy(AuthAction action)
    {
        var clock = new ManualTimeProvider(T0);
        var limiter = new AuthAttemptLimiter(MsOptions.Create(new AuthLimitsOptions()), clock);

        Assert.True(limiter.TryAcquire(action, Ip1, "p@example.com").Allowed);
    }

    [Fact]
    public void Without_email_only_the_ip_is_limited()
    {
        var clock = new ManualTimeProvider(T0);
        var limiter = Create(clock);

        Assert.True(limiter.TryAcquire(AuthAction.Login, Ip1, null).Allowed);
        Assert.True(limiter.TryAcquire(AuthAction.Login, Ip1, "   ").Allowed);
        Assert.True(limiter.TryAcquire(AuthAction.Login, Ip1, "").Allowed);
        Assert.False(limiter.TryAcquire(AuthAction.Login, Ip1, null).Allowed);
    }

    [Fact]
    public void An_unknown_ip_shares_a_single_strict_bucket()
    {
        var clock = new ManualTimeProvider(T0);
        var limiter = Create(clock);

        Assert.True(limiter.TryAcquire(AuthAction.Login, null, "q1@example.com").Allowed);
        Assert.True(limiter.TryAcquire(AuthAction.Login, "", "q2@example.com").Allowed);
        Assert.True(limiter.TryAcquire(AuthAction.Login, "  ", "q3@example.com").Allowed);
        Assert.False(limiter.TryAcquire(AuthAction.Login, null, "q4@example.com").Allowed);
    }

    [Fact]
    public void Ipv6_addresses_of_the_same_64_prefix_share_a_bucket()
    {
        var clock = new ManualTimeProvider(T0);
        var limiter = Create(clock);

        Assert.True(limiter.TryAcquire(AuthAction.Login, "2001:db8:1:2::1", "r1@example.com").Allowed);
        Assert.True(limiter.TryAcquire(AuthAction.Login, "2001:db8:1:2::abcd", "r2@example.com").Allowed);
        Assert.True(limiter.TryAcquire(AuthAction.Login, "2001:db8:1:2:ffff::7", "r3@example.com").Allowed);
        Assert.False(limiter.TryAcquire(AuthAction.Login, "2001:db8:1:2::99", "r4@example.com").Allowed);

        // Un autre /64 est indépendant.
        Assert.True(limiter.TryAcquire(AuthAction.Login, "2001:db8:1:3::1", "r4@example.com").Allowed);
    }

    [Fact]
    public async Task Concurrent_attempts_never_exceed_the_threshold()
    {
        var clock = new ManualTimeProvider(T0);
        var limiter = Create(clock, o => o.Login = new AuthLimitPolicy { MaxPerIp = 50, MaxPerEmail = 1000, WindowSeconds = 60 });

        var allowed = 0;
        await Task.WhenAll(Enumerable.Range(0, 200).Select(i => Task.Run(() =>
        {
            if (limiter.TryAcquire(AuthAction.Login, Ip1, $"s{i}@example.com").Allowed)
                Interlocked.Increment(ref allowed);
        })));

        Assert.Equal(50, allowed);
    }

    [Fact]
    public void Idle_buckets_are_swept_and_do_not_block_later_attempts()
    {
        var clock = new ManualTimeProvider(T0);
        var limiter = Create(clock);

        for (var i = 0; i < 50; i++)
            limiter.TryAcquire(AuthAction.Login, $"198.51.100.{i}", $"t{i}@example.com");

        // Bien après la fenêtre et l'intervalle de nettoyage : l'état est vide, tout repart de zéro.
        clock.Advance(TimeSpan.FromHours(2));
        Assert.True(limiter.TryAcquire(AuthAction.Login, "198.51.100.1", "t1@example.com").Allowed);
    }

    [Fact]
    public void An_invalid_configuration_is_rejected_when_the_limiter_is_created()
    {
        var clock = new ManualTimeProvider(T0);

        var error = Assert.Throws<InvalidOperationException>(() => Create(clock, o =>
            o.ForgotPassword = new AuthLimitPolicy { MaxPerIp = 0, MaxPerEmail = 3, WindowSeconds = 3600 }));

        Assert.Contains("AuthLimits:ForgotPassword:MaxPerIp", error.Message);
    }

    [Fact]
    public void The_default_policies_are_valid()
    {
        Assert.Empty(new AuthLimitsOptions().Validate());
    }

    [Fact]
    public void Validation_names_every_invalid_key()
    {
        var options = new AuthLimitsOptions
        {
            Login = new AuthLimitPolicy { MaxPerIp = 1, MaxPerEmail = -1, WindowSeconds = 0 },
            Routes = new AuthRouteLimit { PermitLimit = 0, WindowSeconds = 100_000 },
        };

        var errors = options.Validate();

        Assert.Contains(errors, e => e.Contains("AuthLimits:Login:MaxPerEmail"));
        Assert.Contains(errors, e => e.Contains("AuthLimits:Login:WindowSeconds"));
        Assert.Contains(errors, e => e.Contains("AuthLimits:Routes:PermitLimit"));
        Assert.Contains(errors, e => e.Contains("AuthLimits:Routes:WindowSeconds"));
        Assert.DoesNotContain(errors, e => e.Contains("AuthLimits:Login:MaxPerIp"));
    }

    [Fact]
    public void The_configuration_section_overrides_only_the_keys_it_sets()
    {
        var configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["AuthLimits:Login:MaxPerIp"] = "7",
                ["AuthLimits:Routes:PermitLimit"] = "12",
            })
            .Build();

        var options = new AuthLimitsOptions();
        configuration.GetSection(AuthLimitsOptions.SectionName).Bind(options);

        Assert.Equal(7, options.Login.MaxPerIp);
        Assert.Equal(10, options.Login.MaxPerEmail);      // défaut conservé
        Assert.Equal(900, options.Login.WindowSeconds);   // défaut conservé
        Assert.Equal(12, options.Routes.PermitLimit);
        Assert.Equal(3, options.ForgotPassword.MaxPerEmail);
    }
}
