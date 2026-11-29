using DvaLabs.Agent24.Infrastructure.Wuzapi;

namespace DvaLabs.Agent24.Web.Endpoints;

public static class WuzapiWebhookEndpoint
{
    /// <summary>Un message texte pèse quelques Ko ; au-delà, ce n'est pas un webhook légitime (médias désactivés côté Wuzapi).</summary>
    private const int MaxBodyBytes = 256 * 1024;

    public static IEndpointRouteBuilder MapWuzapiWebhook(this IEndpointRouteBuilder app)
    {
        app.MapPost("/webhooks/wuzapi/{channelId:guid}", async (
                Guid channelId,
                HttpRequest request,
                WuzapiWebhookHandler handler,
                CancellationToken ct) =>
            {
                if (request.ContentLength > MaxBodyBytes)
                    return Results.StatusCode(StatusCodes.Status413PayloadTooLarge);

                var body = await ReadLimitedAsync(request.Body, MaxBodyBytes, ct);
                if (body is null)
                    return Results.StatusCode(StatusCodes.Status413PayloadTooLarge);

                var signature = request.Headers["x-hmac-signature"].ToString();
                var outcome = await handler.HandleAsync(channelId, body, signature, ct);

                // 2xx dès que l'événement est pris en compte (ou volontairement écarté) : sinon Wuzapi rejoue le webhook.
                return outcome switch
                {
                    WebhookOutcome.Unauthorized => Results.Unauthorized(),
                    WebhookOutcome.NotFound => Results.NotFound(),
                    WebhookOutcome.BadRequest => Results.BadRequest(),
                    _ => Results.Ok(),
                };
            })
            .AllowAnonymous()      // authentifié par signature HMAC, pas par cookie
            .DisableAntiforgery(); // appel serveur à serveur

        return app;
    }

    private static async Task<byte[]?> ReadLimitedAsync(Stream stream, int maxBytes, CancellationToken ct)
    {
        using var buffer = new MemoryStream();
        var chunk = new byte[8192];
        int read;
        while ((read = await stream.ReadAsync(chunk, ct)) > 0)
        {
            if (buffer.Length + read > maxBytes) return null;
            buffer.Write(chunk, 0, read);
        }
        return buffer.ToArray();
    }
}
