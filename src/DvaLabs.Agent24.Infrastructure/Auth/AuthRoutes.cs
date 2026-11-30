using Microsoft.AspNetCore.Http;

namespace DvaLabs.Agent24.Infrastructure.Auth;

/// <summary>
/// Routes des pages d'authentification, source unique pour le rate limiting par IP et les en-têtes
/// (Referrer-Policy). À compléter si une page d'authentification est ajoutée.
/// </summary>
public static class AuthRoutes
{
    public static readonly IReadOnlyList<string> Paths =
        ["/login", "/register", "/activate", "/forgot-password", "/reset-password"];

    public static bool IsAuthPath(PathString path)
    {
        foreach (var route in Paths)
        {
            if (path.StartsWithSegments(route, StringComparison.OrdinalIgnoreCase))
                return true;
        }

        return false;
    }
}
