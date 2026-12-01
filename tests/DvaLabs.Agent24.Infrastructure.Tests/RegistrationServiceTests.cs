using DvaLabs.Agent24.Application.Abstractions;
using DvaLabs.Agent24.Application.Auth;
using DvaLabs.Agent24.Domain;
using DvaLabs.Agent24.Domain.Entities;
using DvaLabs.Agent24.Infrastructure.Auth;
using DvaLabs.Agent24.Infrastructure.Persistence;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace DvaLabs.Agent24.Infrastructure.Tests;

public sealed class RegistrationServiceTests : IDisposable
{
    private const string StrongPassword = AuthTestHost.StrongPassword;

    private readonly AuthTestHost _host = new();

    public void Dispose() => _host.Dispose();

    private async Task AssertNothingCreatedAsync()
    {
        await using var db = _host.Db.CreateContext(null);
        Assert.Equal(0, await db.Tenants.CountAsync());
        Assert.Equal(0, await db.Users.CountAsync());
        Assert.Equal(0, await db.AuthCodes.CountAsync());
        Assert.Equal(0, await db.OutboundEmails.CountAsync());
    }

    [Fact]
    public async Task Register_creates_tenant_unactivated_owner_consent_code_and_email_together()
    {
        var result = await _host.RegisterAsync("awa@example.com", "Boutique Awa", fullName: "Awa Koné", terms: "2026-11");

        Assert.True(result.Succeeded, string.Join(" | ", result.Errors));
        Assert.Equal(RegistrationStatus.Succeeded, result.Status);
        Assert.NotNull(result.UserId);

        await using var db = _host.Db.CreateContext(null);
        var tenant = await db.Tenants.SingleAsync();
        var user = await db.Users.SingleAsync();
        Assert.Equal("Boutique Awa", tenant.Name);
        Assert.Equal(result.UserId, user.Id);
        Assert.Equal(tenant.Id, user.TenantId);
        Assert.Equal("Awa Koné", user.FullName);
        Assert.False(user.EmailConfirmed);

        // Consentement : version des CGU et horodatage.
        Assert.Equal("2026-11", user.TermsVersion);
        Assert.Equal(AuthTestHost.T0, user.TermsAcceptedAt);
        Assert.Equal(AuthTestHost.T0, user.CreatedAt);

        // Rôle Owner.
        await using var scope = _host.Provider.CreateAsyncScope();
        var userManager = scope.ServiceProvider.GetRequiredService<UserManager<ApplicationUser>>();
        var tracked = await userManager.FindByIdAsync(user.Id.ToString());
        Assert.True(await userManager.IsInRoleAsync(tracked!, AuthRoles.Owner));

        // Code d'activation : une ligne, hachée, valable 15 minutes ; un e-mail en file vers l'adresse.
        var row = await db.AuthCodes.SingleAsync();
        Assert.Equal(user.Id, row.UserId);
        Assert.Equal(AuthCodePurpose.Activation, row.Purpose);
        Assert.Equal(AuthTestHost.T0 + ActivationCodePolicy.Validity, row.ExpiresAt);
        Assert.Equal(0, row.Attempts);
        Assert.Null(row.ConsumedAt);
        var email = await db.OutboundEmails.SingleAsync();
        Assert.Equal("awa@example.com", email.Recipient);
    }

    [Fact]
    public async Task The_emailed_code_matches_the_stored_hash_and_only_the_hash_is_stored()
    {
        await _host.RegisterAsync();
        var code = await _host.LatestCodeAsync("awa@example.com");

        var user = await _host.UserAsync("awa@example.com");
        var row = await _host.CodeRowAsync("awa@example.com");

        var hasher = _host.Provider.GetRequiredService<CodeHasher>();
        Assert.True(hasher.Verify(AuthCodePurpose.Activation, user.Id, code, row.CodeHash));
        Assert.DoesNotContain(code, row.CodeHash); // jamais le code en clair
        Assert.Equal(AuthCode.CodeHashLength, row.CodeHash.Length);
    }

    [Fact]
    public async Task Register_trims_the_fields()
    {
        var result = await _host.RegisterAsync("  awa@example.com ", "  Boutique Awa ", fullName: "  Awa Koné  ");

        Assert.True(result.Succeeded, string.Join(" | ", result.Errors));
        var user = await _host.UserAsync("awa@example.com");
        Assert.Equal("Awa Koné", user.FullName);
        await using var db = _host.Db.CreateContext(null);
        Assert.Equal("Boutique Awa", (await db.Tenants.SingleAsync()).Name);
    }

    [Fact]
    public async Task Register_with_a_duplicate_email_says_so_clearly_and_creates_nothing_more()
    {
        await _host.RegisterAsync("awa@example.com", "Boutique Awa");

        var second = await _host.RegisterAsync("awa@example.com", "Autre boutique");

        Assert.False(second.Succeeded);
        Assert.Equal(RegistrationStatus.EmailAlreadyUsed, second.Status);
        Assert.Equal(RegistrationResult.EmailAlreadyUsedMessage, Assert.Single(second.Errors));
        Assert.Equal("Cette adresse e-mail est déjà utilisée.", RegistrationResult.EmailAlreadyUsedMessage);

        await using var db = _host.Db.CreateContext(null);
        Assert.Equal(1, await db.Tenants.CountAsync());
        Assert.Equal(1, await db.Users.CountAsync());
        Assert.Equal(1, await db.AuthCodes.CountAsync());
        Assert.Equal(1, await db.OutboundEmails.CountAsync());
    }

    [Fact]
    public async Task Duplicate_detection_ignores_letter_case()
    {
        await _host.RegisterAsync("awa@example.com", "Boutique Awa");

        var second = await _host.RegisterAsync("AWA@Example.COM", "Autre boutique");

        Assert.Equal(RegistrationStatus.EmailAlreadyUsed, second.Status);
    }

    [Fact]
    public async Task A_pending_unactivated_account_also_blocks_its_address()
    {
        // Pas d'exception pour les comptes en attente : la purge (7 jours) libère l'adresse, pas l'inscription répétée.
        await _host.RegisterAsync("awa@example.com", "Boutique Awa");

        var again = await _host.RegisterAsync("awa@example.com", "Boutique Awa");

        Assert.Equal(RegistrationStatus.EmailAlreadyUsed, again.Status);
    }

    [Fact]
    public async Task Register_with_a_weak_password_creates_nothing()
    {
        var result = await _host.RegisterAsync(password: "court");

        Assert.False(result.Succeeded);
        Assert.Equal(RegistrationStatus.Invalid, result.Status);
        await AssertNothingCreatedAsync();
    }

    [Theory]
    [InlineData("a1!xxxx")]                    // 7 caractères
    [InlineData("40291!73")]                   // pas de lettre
    [InlineData("kolopaxu!")]                  // pas de chiffre
    [InlineData("kolopaxu7")]                  // pas de caractère spécial
    [InlineData("Password1!")]                 // mot de passe courant
    [InlineData("P@ssw0rd2024!")]              // variante d'un mot de passe courant
    [InlineData("")]                           // vide
    public async Task Register_refuses_every_password_that_breaks_a_rule_and_creates_nothing(string password)
    {
        var result = await _host.RegisterAsync(password: password);

        Assert.False(result.Succeeded);
        Assert.NotEmpty(result.Errors);
        await AssertNothingCreatedAsync();
    }

    [Fact]
    public async Task Register_refuses_a_password_of_129_characters_but_accepts_128()
    {
        var tooLong = await _host.RegisterAsync(password: "a1!" + new string('x', 126));
        var longest = await _host.RegisterAsync(password: "a1!" + new string('x', 125));

        Assert.False(tooLong.Succeeded);
        Assert.Equal("Le mot de passe ne doit pas dépasser 128 caractères.", Assert.Single(tooLong.Errors));
        Assert.True(longest.Succeeded, string.Join(" | ", longest.Errors));
    }

    [Fact]
    public async Task Register_accepts_a_password_of_8_characters()
    {
        var result = await _host.RegisterAsync(password: "k9#Vq2!m");

        Assert.True(result.Succeeded, string.Join(" | ", result.Errors));
    }

    [Fact]
    public async Task Register_reports_password_errors_in_french()
    {
        var result = await _host.RegisterAsync(password: "court");

        Assert.Contains("Le mot de passe doit contenir au moins 8 caractères.", result.Errors);
        Assert.Contains("Le mot de passe doit contenir au moins un chiffre.", result.Errors);
        Assert.Contains("Le mot de passe doit contenir au moins un caractère spécial (par exemple ! ou @).", result.Errors);
        Assert.All(result.Errors, e => Assert.DoesNotContain("Passwords must", e));
    }

    [Theory]
    [InlineData("", "Boutique", "a@example.com", "2026-11")]                      // nom complet manquant
    [InlineData("   ", "Boutique", "a@example.com", "2026-11")]                   // nom complet blanc
    [InlineData("Awa", "", "a@example.com", "2026-11")]                           // entreprise manquante
    [InlineData("Awa", "Boutique", "", "2026-11")]                                // e-mail manquant
    [InlineData("Awa", "Boutique", "pas-un-email", "2026-11")]                    // e-mail invalide
    [InlineData("Awa", "Boutique", "a b@example.com", "2026-11")]                 // e-mail avec espace
    [InlineData("Awa", "Boutique", "a@example.com", "")]                          // CGU non acceptées
    [InlineData("Awa", "Boutique", "a@example.com", "2026 11")]                   // version avec espace
    public async Task Register_refuses_missing_or_malformed_fields_and_creates_nothing(
        string fullName, string company, string email, string terms)
    {
        var result = await _host.RegisterAsync(email, company, fullName: fullName, terms: terms);

        Assert.Equal(RegistrationStatus.Invalid, result.Status);
        Assert.NotEmpty(result.Errors);
        await AssertNothingCreatedAsync();
    }

    [Fact]
    public async Task Register_refuses_too_long_names_and_terms_version()
    {
        var longName = new string('a', ApplicationUser.FullNameMaxLength + 1);
        var longCompany = new string('b', RegistrationService.CompanyNameMaxLength + 1);
        var longTerms = new string('c', ApplicationUser.TermsVersionMaxLength + 1);

        Assert.Equal(RegistrationStatus.Invalid, (await _host.RegisterAsync(fullName: longName)).Status);
        Assert.Equal(RegistrationStatus.Invalid, (await _host.RegisterAsync(company: longCompany)).Status);
        Assert.Equal(RegistrationStatus.Invalid, (await _host.RegisterAsync(terms: longTerms)).Status);
        await AssertNothingCreatedAsync();

        // Les longueurs maximales exactes passent.
        var ok = await _host.RegisterAsync(
            fullName: new string('a', ApplicationUser.FullNameMaxLength),
            company: new string('b', RegistrationService.CompanyNameMaxLength),
            terms: new string('c', ApplicationUser.TermsVersionMaxLength));
        Assert.True(ok.Succeeded, string.Join(" | ", ok.Errors));
    }

    [Fact]
    public async Task Register_is_all_or_nothing_when_the_email_cannot_be_queued()
    {
        using var host = new AuthTestHost(configure: s => s.AddScoped<IEmailOutbox, ThrowingOutbox>());

        await Assert.ThrowsAsync<InvalidOperationException>(() => host.RegisterAsync());

        // Ni entreprise, ni utilisateur, ni rôle, ni code : la transaction a été annulée.
        await using var db = host.Db.CreateContext(null);
        Assert.Equal(0, await db.Tenants.CountAsync());
        Assert.Equal(0, await db.Users.CountAsync());
        Assert.Equal(0, await db.UserRoles.CountAsync());
        Assert.Equal(0, await db.AuthCodes.CountAsync());
    }

    [Fact]
    public async Task Register_is_rate_limited_per_ip_and_creates_nothing_when_refused()
    {
        using var host = new AuthTestHost(limits: o => o.Register = new() { MaxPerIp = 1, MaxPerEmail = 10, WindowSeconds = 3600 });

        var first = await host.RegisterAsync("a@example.com", ip: "203.0.113.5");
        var second = await host.RegisterAsync("b@example.com", ip: "203.0.113.5");
        var otherIp = await host.RegisterAsync("c@example.com", ip: "203.0.113.6");

        Assert.True(first.Succeeded);
        Assert.Equal(RegistrationStatus.RateLimited, second.Status);
        Assert.True(second.RetryAfter > TimeSpan.Zero);
        Assert.True(otherIp.Succeeded);

        await using var db = host.Db.CreateContext(null);
        Assert.Equal(2, await db.Users.CountAsync());
        Assert.Null(await db.Users.SingleOrDefaultAsync(u => u.Email == "b@example.com"));
    }

    [Fact]
    public async Task Invalid_input_does_not_consume_a_rate_limit_attempt()
    {
        using var host = new AuthTestHost(limits: o => o.Register = new() { MaxPerIp = 1, MaxPerEmail = 10, WindowSeconds = 3600 });

        var invalid = await host.RegisterAsync("pas-un-email", ip: "203.0.113.5");
        var valid = await host.RegisterAsync("a@example.com", ip: "203.0.113.5");

        Assert.Equal(RegistrationStatus.Invalid, invalid.Status);
        Assert.True(valid.Succeeded);
    }

    [Fact]
    public async Task Two_registrations_get_two_separate_tenants()
    {
        var a = await _host.RegisterAsync("a@example.com", "Boutique A");
        var b = await _host.RegisterAsync("b@example.com", "Boutique B");

        Assert.True(a.Succeeded);
        Assert.True(b.Succeeded);

        var userA = await _host.UserAsync("a@example.com");
        var userB = await _host.UserAsync("b@example.com");
        Assert.NotEqual(userA.TenantId, userB.TenantId);

        await using var db = _host.Db.CreateContext(null);
        Assert.Equal(2, await db.Tenants.CountAsync());
        Assert.Equal("Boutique A", (await db.Tenants.SingleAsync(t => t.Id == userA.TenantId)).Name);
        Assert.Equal("Boutique B", (await db.Tenants.SingleAsync(t => t.Id == userB.TenantId)).Name);
        // Un code par compte, jamais partagé.
        Assert.Equal(2, await db.AuthCodes.Select(c => c.UserId).Distinct().CountAsync());
    }

    [Fact]
    public void RegisterRequest_never_prints_the_password()
    {
        var request = new RegisterRequest("Awa", "Boutique", "awa@example.com", "Secret-42!", "2026-11");

        Assert.DoesNotContain("Secret-42!", request.ToString());
        Assert.DoesNotContain("awa@example.com", request.ToString());
    }

    private sealed class ThrowingOutbox : IEmailOutbox
    {
        public Task EnqueueAsync(EmailMessage message, CancellationToken ct = default) =>
            throw new InvalidOperationException("Panne simulée de l'outbox.");
    }
}
