using DvaLabs.Agent24.Application.Abstractions;
using DvaLabs.Agent24.Domain.Entities;
using DvaLabs.Agent24.Infrastructure.Persistence;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;

namespace DvaLabs.Agent24.Infrastructure.Auth;

public sealed class RegistrationService(AppDbContext db, UserManager<ApplicationUser> userManager)
    : IRegistrationService
{
    public async Task<RegistrationResult> RegisterAsync(RegisterRequest request, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(request.CompanyName))
            return RegistrationResult.Failure("Le nom de l'entreprise est obligatoire.");
        if (string.IsNullOrWhiteSpace(request.Email))
            return RegistrationResult.Failure("L'adresse e-mail est obligatoire.");

        var email = request.Email.Trim();
        var tenant = new Tenant(request.CompanyName);
        var user = new ApplicationUser
        {
            Id = Guid.CreateVersion7(),
            UserName = email,
            Email = email,
            TenantId = tenant.Id
        };

        // Tenant + utilisateur : tout ou rien.
        await using var tx = await db.Database.BeginTransactionAsync(ct);

        db.Tenants.Add(tenant);
        await db.SaveChangesAsync(ct);

        var result = await userManager.CreateAsync(user, request.Password);
        if (!result.Succeeded)
        {
            await tx.RollbackAsync(ct);
            db.Entry(tenant).State = EntityState.Detached;
            // Distinct : le nom d'utilisateur est l'adresse e-mail, Identity signale donc deux fois le même doublon.
            return RegistrationResult.Failure(result.Errors.Select(e => e.Description).Distinct().ToArray());
        }

        await tx.CommitAsync(ct);
        return RegistrationResult.Success(user.Id);
    }
}
