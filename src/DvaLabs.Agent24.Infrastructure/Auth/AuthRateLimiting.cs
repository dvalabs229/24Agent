using System.Globalization;
using System.Threading.RateLimiting;
using DvaLabs.Agent24.Infrastructure.Options;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;

namespace DvaLabs.Agent24.Infrastructure.Auth;

/// <summary>
/// Middleware RateLimiter d'ASP.NET Core : plafond de requêtes par IP sur les pages d'authentification (réponse 429).
/// C'est le premier filet, grossier ; <see cref="AuthAttemptLimiter"/> affine par action et par e-mail dans les services.
/// </summary>
public static class AuthRateLimiting
{
    public const string RejectionMessage = "Trop de requêtes. Réessayez dans quelques instants.";

    /// <summary>Enregistre le limiteur ; à compléter par <c>app.UseRateLimiter()</c> après UseForwardedHeaders.</summary>
    public static IServiceCollection AddAgent24RateLimiter(this IServiceCollection services)
    {
        services.AddRateLimiter();
        // Configuration par IOptions : les seuils viennent de la section « AuthLimits ».
        services.AddOptions<RateLimiterOptions>()
            .Configure<IOptions<AuthLimitsOptions>>((rate, limits) => Configure(rate, limits.Value));
        return services;
    }

    public static void Configure(RateLimiterOptions rate, AuthLimitsOptions limits)
    {
        var errors = limits.Validate();
        if (errors.Count > 0)
            throw new InvalidOperationException("Configuration AuthLimits invalide : " + string.Join(" ", errors));

        rate.RejectionStatusCode = StatusCodes.Status429TooManyRequests;
        rate.GlobalLimiter = PartitionedRateLimiter.Create<HttpContext, string>(
            context => GetPartition(context, limits.Routes));
        rate.OnRejected = async (context, ct) =>
        {
            var response = context.HttpContext.Response;
            if (context.Lease.TryGetMetadata(MetadataName.RetryAfter, out var retryAfter))
                response.Headers["Retry-After"] = ((int)Math.Ceiling(retryAfter.TotalSeconds)).ToString(CultureInfo.InvariantCulture);
            response.ContentType = "text/plain; charset=utf-8";
            await response.WriteAsync(RejectionMessage, ct);
        };
    }

    /// <summary>Une fenêtre glissante par IP sur les routes d'authentification ; aucune limite ailleurs (console, webhooks, ressources).</summary>
    public static RateLimitPartition<string> GetPartition(HttpContext context, AuthRouteLimit routes)
    {
        if (!AuthRoutes.IsAuthPath(context.Request.Path))
            return RateLimitPartition.GetNoLimiter("hors-authentification");

        var key = "auth:" + ClientAddress.Key(context.Connection.RemoteIpAddress);
        return RateLimitPartition.GetSlidingWindowLimiter(key, _ => new SlidingWindowRateLimiterOptions
        {
            PermitLimit = routes.PermitLimit,
            Window = TimeSpan.FromSeconds(routes.WindowSeconds),
            SegmentsPerWindow = Math.Clamp(routes.WindowSeconds, 1, 6),
            QueueLimit = 0,
            AutoReplenishment = true,
        });
    }
}
