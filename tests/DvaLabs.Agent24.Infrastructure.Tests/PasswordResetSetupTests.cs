using DvaLabs.Agent24.Application.Abstractions;
using DvaLabs.Agent24.Application.Auth;
using DvaLabs.Agent24.Infrastructure.Auth;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Identity;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;

namespace DvaLabs.Agent24.Infrastructure.Tests;

/// <summary>Câblage de la réinitialisation (A4.1) : fournisseur de jeton nommé, durée, contrôle du SecurityStamp, enregistrement du service.</summary>
public sealed class PasswordResetSetupTests : IDisposable
{
    private readonly AuthTestHost _host = new();

    public void Dispose() => _host.Dispose();

    [Fact]
    public void The_reset_token_lives_30_minutes()
    {
        Assert.Equal(30, PasswordResetPolicy.ValidityMinutes);

        var options = _host.Provider.GetRequiredService<IOptions<PasswordResetTokenProviderOptions>>().Value;

        Assert.Equal(TimeSpan.FromMinutes(30), options.TokenLifespan);
    }

    [Fact]
    public void The_other_identity_tokens_keep_their_own_default_lifespan()
    {
        // Le fournisseur dédié a ses propres options : celles des autres jetons ne sont pas modifiées.
        var defaults = _host.Provider.GetRequiredService<IOptions<DataProtectionTokenProviderOptions>>().Value;

        Assert.Equal(TimeSpan.FromDays(1), defaults.TokenLifespan);
        Assert.NotEqual(AuthSetup.PasswordResetTokenProviderName, defaults.Name);
    }

    [Fact]
    public void The_named_provider_is_the_only_token_provider_and_is_the_one_used_for_password_resets()
    {
        var identity = _host.Provider.GetRequiredService<IOptions<IdentityOptions>>().Value;

        Assert.Equal("PasswordReset", AuthSetup.PasswordResetTokenProviderName);
        Assert.Equal(AuthSetup.PasswordResetTokenProviderName, identity.Tokens.PasswordResetTokenProvider);
        Assert.Equal(new[] { AuthSetup.PasswordResetTokenProviderName }, identity.Tokens.ProviderMap.Keys.ToArray());
    }

    [Fact]
    public void Sessions_are_rechecked_against_the_security_stamp_every_minute()
    {
        var options = _host.Provider.GetRequiredService<IOptions<SecurityStampValidatorOptions>>().Value;

        Assert.Equal(TimeSpan.FromMinutes(1), options.ValidationInterval);
        Assert.Equal(AuthSetup.SecurityStampValidationInterval, options.ValidationInterval);
    }

    [Fact]
    public void The_application_cookie_validates_the_security_stamp()
    {
        // AddIdentityCookies branche SecurityStampValidator sur le cookie : sans cet évènement, l'intervalle ci-dessus ne servirait à rien.
        var cookie = _host.Provider.GetRequiredService<IOptionsMonitor<CookieAuthenticationOptions>>()
            .Get(IdentityConstants.ApplicationScheme);

        Assert.NotNull(cookie.Events.OnValidatePrincipal);
    }

    [Fact]
    public async Task The_service_is_registered_and_resolves_with_its_dependencies()
    {
        var resolved = await _host.RunAsync(sp => Task.FromResult(sp.GetRequiredService<IPasswordResetService>()));

        Assert.IsType<PasswordResetService>(resolved);
    }

    [Fact]
    public void The_address_hash_is_stable_keyed_and_distinct_from_code_hashes()
    {
        var hasher = _host.Provider.GetRequiredService<CodeHasher>();

        var first = hasher.HashAddress("AWA@EXAMPLE.COM");

        Assert.Equal(first, hasher.HashAddress("AWA@EXAMPLE.COM"));
        Assert.NotEqual(first, hasher.HashAddress("AWB@EXAMPLE.COM"));
        Assert.Equal(64, first.Length);
        Assert.DoesNotContain("awa", first, StringComparison.OrdinalIgnoreCase);
        // Un autre secret donne un autre haché : la base seule ne permet pas de retrouver les adresses.
        var other = new CodeHasher(Microsoft.Extensions.Options.Options.Create(
            new DvaLabs.Agent24.Infrastructure.Options.AuthOptions { CodePepper = new string('z', 40) }));
        Assert.NotEqual(first, other.HashAddress("AWA@EXAMPLE.COM"));
    }
}
