using DvaLabs.Agent24.Application.Abstractions;
using DvaLabs.Agent24.Application.Auth;
using DvaLabs.Agent24.Domain.Entities;
using DvaLabs.Agent24.Infrastructure.Mailing;
using DvaLabs.Agent24.Infrastructure.Persistence;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;

namespace DvaLabs.Agent24.Infrastructure.Auth;

/// <summary>
/// Inscription (ADR-015) : Tenant, utilisateur non activé, rôle Owner, consentement, code d'activation et e-mail,
/// dans UNE transaction. Aucun journal ne contient d'adresse, de mot de passe ni de code.
/// </summary>
public sealed class RegistrationService(
    AppDbContext db,
    UserManager<ApplicationUser> userManager,
    RoleManager<IdentityRole<Guid>> roleManager,
    ActivationCodeIssuer issuer,
    IAuthAttemptLimiter limiter,
    TimeProvider clock) : IRegistrationService
{
    /// <summary>Longueur maximale du nom d'entreprise (colonne Tenants.Name).</summary>
    public const int CompanyNameMaxLength = 200;

    public async Task<RegistrationResult> RegisterAsync(RegisterRequest request, string? ipAddress = null, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(request);

        var fullName = Clean(request.FullName);
        var companyName = Clean(request.CompanyName);
        var email = Clean(request.Email);
        var termsVersion = Clean(request.TermsVersion);
        var password = request.Password ?? string.Empty;

        var errors = Validate(fullName, companyName, email, termsVersion);
        if (errors.Count > 0)
            return RegistrationResult.Failure(errors.ToArray());

        // Après la validation (une saisie invalide ne consomme pas de tentative), avant tout accès à la base.
        var limit = limiter.TryAcquire(AuthAction.Register, ipAddress, email);
        if (!limit.Allowed)
            return RegistrationResult.TooManyAttempts(limit.RetryAfter);

        // Un doublon est signalé clairement : l'inscription ne peut pas le cacher. Vérifié avant de créer quoi que ce soit.
        if (await userManager.FindByEmailAsync(email) is not null)
            return RegistrationResult.DuplicateEmail();

        try
        {
            // Tenant + utilisateur + rôle + code + e-mail : tout ou rien.
            await using var tx = await db.Database.BeginTransactionAsync(ct);

            var now = clock.GetUtcNow();
            var tenant = new Tenant(companyName);
            var user = new ApplicationUser
            {
                Id = Guid.CreateVersion7(),
                UserName = email,
                Email = email,
                TenantId = tenant.Id,
                FullName = fullName,
                // La preuve du consentement : quand, et quelle version des CGU.
                TermsAcceptedAt = now,
                TermsVersion = termsVersion,
                CreatedAt = now,
            };

            db.Tenants.Add(tenant);
            await db.SaveChangesAsync(ct);

            var created = await userManager.CreateAsync(user, password);
            if (!created.Succeeded)
            {
                await tx.RollbackAsync(ct);
                db.ChangeTracker.Clear();
                return FromIdentityErrors(created.Errors);
            }

            await EnsureOwnerRoleAsync();
            var inRole = await userManager.AddToRoleAsync(user, AuthRoles.Owner);
            if (!inRole.Succeeded)
                throw new InvalidOperationException(
                    "Attribution du rôle Owner impossible : " + string.Join(", ", inRole.Errors.Select(e => e.Code)));

            // Le code est haché et l'e-mail enfilé avec la même sauvegarde ; une panne ici annule tout (la transaction n'est pas validée).
            await issuer.IssueFirstAsync(user, ct);

            await tx.CommitAsync(ct);
            return RegistrationResult.Success(user.Id);
        }
        catch (DbUpdateException)
        {
            // Course : une autre inscription avec la même adresse vient de passer (index unique sur le nom d'utilisateur).
            db.ChangeTracker.Clear();
            if (await userManager.FindByEmailAsync(email) is not null)
                return RegistrationResult.DuplicateEmail();
            throw;
        }
    }

    private static string Clean(string? value) => value?.Trim() ?? string.Empty;

    private static List<string> Validate(string fullName, string companyName, string email, string termsVersion)
    {
        var errors = new List<string>();

        if (fullName.Length == 0)
            errors.Add("Le nom complet est obligatoire.");
        else if (fullName.Length > ApplicationUser.FullNameMaxLength || fullName.Any(char.IsControl))
            errors.Add($"Le nom complet est invalide ({ApplicationUser.FullNameMaxLength} caractères maximum).");

        if (companyName.Length == 0)
            errors.Add("Le nom de l'entreprise est obligatoire.");
        else if (companyName.Length > CompanyNameMaxLength || companyName.Any(char.IsControl))
            errors.Add($"Le nom de l'entreprise est invalide ({CompanyNameMaxLength} caractères maximum).");

        if (email.Length == 0)
            errors.Add("L'adresse e-mail est obligatoire.");
        else if (!EmailAddressParser.TryParse(email, out _))
            errors.Add("Adresse e-mail invalide.");

        if (termsVersion.Length == 0)
            errors.Add("L'acceptation des conditions d'utilisation est obligatoire.");
        else if (termsVersion.Length > ApplicationUser.TermsVersionMaxLength || termsVersion.Any(c => char.IsControl(c) || char.IsWhiteSpace(c)))
            errors.Add("La version des conditions d'utilisation est invalide.");

        return errors;
    }

    private static RegistrationResult FromIdentityErrors(IEnumerable<IdentityError> identityErrors)
    {
        var list = identityErrors.ToList();
        // Course avec une autre inscription : Identity signale le doublon.
        if (list.Any(e => e.Code is nameof(IdentityErrorDescriber.DuplicateEmail) or nameof(IdentityErrorDescriber.DuplicateUserName)))
            return RegistrationResult.DuplicateEmail();

        // Distinct : le nom d'utilisateur est l'adresse e-mail, Identity peut donc signaler deux fois le même problème.
        return RegistrationResult.Failure(list.Select(e => e.Description).Distinct().ToArray());
    }

    /// <summary>
    /// La migration A3.1 crée le rôle Owner ; ce filet ne sert que sur une base sans migration (tests) et ne coûte
    /// qu'une lecture.
    /// </summary>
    private async Task EnsureOwnerRoleAsync()
    {
        if (await roleManager.RoleExistsAsync(AuthRoles.Owner)) return;

        var created = await roleManager.CreateAsync(new IdentityRole<Guid>(AuthRoles.Owner) { Id = Guid.CreateVersion7() });
        if (!created.Succeeded && !await roleManager.RoleExistsAsync(AuthRoles.Owner))
            throw new InvalidOperationException("Création du rôle Owner impossible.");
    }
}
