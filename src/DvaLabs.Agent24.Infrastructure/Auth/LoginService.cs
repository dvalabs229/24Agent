using DvaLabs.Agent24.Application.Abstractions;
using Microsoft.AspNetCore.Identity;

namespace DvaLabs.Agent24.Infrastructure.Auth;

/// <summary>
/// Connexion (ADR-015) : convertit le résultat d'Identity en <see cref="LoginOutcome"/>.
/// Identity vérifie « compte activé » AVANT le mot de passe : sans précaution, n'importe qui apprendrait quelles adresses
/// attendent une activation. Ici, un compte non activé n'est signalé qu'après un mot de passe exact.
/// Limite assumée : la limitation des tentatives de connexion elle-même (AuthAction.Login) reste celle du middleware HTTP
/// et du verrouillage Identity ; seul l'envoi du code est limité ici (par le service d'activation).
/// </summary>
public sealed class LoginService(
    UserManager<ApplicationUser> userManager,
    SignInManager<ApplicationUser> signInManager,
    IAccountActivationService activation) : ILoginService
{
    public async Task<LoginOutcome> LoginAsync(string email, string password, string? ipAddress = null, CancellationToken ct = default)
    {
        var address = email?.Trim() ?? string.Empty;
        var secret = password ?? string.Empty;

        var user = address.Length == 0 ? null : await userManager.FindByEmailAsync(address);
        if (user is null)
        {
            // Même coût qu'un vrai contrôle : le temps de réponse ne distingue pas adresse inconnue et mot de passe faux.
            userManager.PasswordHasher.HashPassword(new ApplicationUser(), secret);
            return LoginOutcome.InvalidCredentials;
        }

        if (await userManager.IsLockedOutAsync(user))
            return LoginOutcome.LockedOut;

        if (!user.EmailConfirmed)
            return await LoginUnactivatedAsync(user, address, secret, ipAddress, ct);

        var result = await signInManager.PasswordSignInAsync(user, secret, isPersistent: true, lockoutOnFailure: true);
        if (result.Succeeded) return LoginOutcome.Succeeded;
        if (result.IsLockedOut) return LoginOutcome.LockedOut;
        return LoginOutcome.InvalidCredentials;
    }

    private async Task<LoginOutcome> LoginUnactivatedAsync(
        ApplicationUser user, string address, string password, string? ipAddress, CancellationToken ct)
    {
        // Contrôle du mot de passe sans passer par SignInManager (qui refuserait avant de le lire) ; les échecs comptent pour le verrouillage.
        if (!await userManager.CheckPasswordAsync(user, password))
        {
            await userManager.AccessFailedAsync(user);
            return await userManager.IsLockedOutAsync(user) ? LoginOutcome.LockedOut : LoginOutcome.InvalidCredentials;
        }

        await userManager.ResetAccessFailedCountAsync(user);

        // Nouveau code, soumis au délai de 60 s et à la limitation des envois. Un refus (trop tôt, trop de demandes) ne change pas
        // la réponse : le compte reste « non activé », l'écran d'activation dira quand redemander un code. Aucune session n'est ouverte.
        await activation.ResendAsync(address, ipAddress, ct);
        return LoginOutcome.NotActivated;
    }
}
