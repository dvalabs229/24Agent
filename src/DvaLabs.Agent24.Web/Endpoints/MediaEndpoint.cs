using DvaLabs.Agent24.Application.Abstractions;
using DvaLabs.Agent24.Application.Media;

namespace DvaLabs.Agent24.Web.Endpoints;

public static class MediaEndpoint
{
    public static IEndpointRouteBuilder MapMedia(this IEndpointRouteBuilder app)
    {
        app.MapGet(MediaRoutes.Prefix + "/{token}", async (
                string token,
                HttpContext http,
                IMediaUrlSigner signer,
                IMediaStorage storage,
                CancellationToken ct) =>
            {
                // 404 uniforme (jeton falsifié, expiré, fichier supprimé ou absent) : la réponse n'apprend rien à qui sonde.
                if (!signer.TryValidate(token, out var claims)
                    || !MediaKey.TryParse(claims.Key, out var parts)
                    || parts.TenantId != claims.TenantId)
                    return Results.NotFound();

                // Le type servi vient de l'extension de la clé (liste blanche), jamais d'une donnée de l'utilisateur.
                var info = MediaTypes.FindByExtension(parts.Extension);
                if (info is null)
                    return Results.NotFound();

                Stream? stream;
                try
                {
                    stream = await storage.OpenReadAsync(claims.Key, ct);
                }
                catch (MediaStorageException)
                {
                    return Results.NotFound();
                }

                if (stream is null)
                    return Results.NotFound();

                var headers = http.Response.Headers;
                headers["X-Content-Type-Options"] = "nosniff";
                // Privé et court : le fichier appartient à un tenant ; le lien, lui, expire en quelques minutes.
                headers["Cache-Control"] = "private, max-age=60";
                // Le jeton est dans l'URL : il ne doit pas fuir par le Referer. Et rien ne doit s'exécuter depuis ce contenu.
                headers["Referrer-Policy"] = "no-referrer";
                headers["Content-Security-Policy"] = "default-src 'none'; sandbox";

                // Documents téléchargés plutôt qu'affichés ; nom neutre (l'identifiant), jamais un nom fourni par l'utilisateur.
                var downloadName = info.Category == MediaCategory.Document ? $"{parts.Id}.{parts.Extension}" : null;

                // Plages d'octets : nécessaires à la lecture (avance rapide) des vocaux sur certains navigateurs.
                return Results.Stream(stream, contentType: info.Mime, fileDownloadName: downloadName, enableRangeProcessing: true);
            })
            .AllowAnonymous()      // tout vient du jeton signé, pas du cookie de connexion
            .DisableAntiforgery(); // lecture seule, sans formulaire

        return app;
    }
}
