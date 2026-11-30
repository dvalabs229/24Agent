using DvaLabs.Agent24.Infrastructure.Auth;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;

namespace DvaLabs.Agent24.Infrastructure.Security;

/// <summary>
/// En-têtes de sécurité de base. Pas de CSP complète ici : seule la directive frame-ancestors est posée (avec
/// X-Frame-Options pour les anciens navigateurs) ; la CSP complète viendra séparément.
/// </summary>
public sealed class SecurityHeadersMiddleware(RequestDelegate next)
{
    public Task InvokeAsync(HttpContext context)
    {
        var headers = context.Response.Headers;

        // Le navigateur ne doit pas « deviner » un type de contenu différent de celui annoncé.
        headers["X-Content-Type-Options"] = "nosniff";
        // Anti-clickjacking : l'application n'a pas vocation à être affichée dans un cadre.
        headers["X-Frame-Options"] = "DENY";
        headers["Content-Security-Policy"] = "frame-ancestors 'none'";

        // Les liens d'activation et de réinitialisation portent un jeton dans l'URL : il ne doit jamais fuir par le Referer.
        if (AuthRoutes.IsAuthPath(context.Request.Path))
            headers["Referrer-Policy"] = "no-referrer";

        return next(context);
    }
}

public static class SecurityHeadersExtensions
{
    public static IApplicationBuilder UseAgent24SecurityHeaders(this IApplicationBuilder app) =>
        app.UseMiddleware<SecurityHeadersMiddleware>();
}
