using System.Globalization;

namespace DvaLabs.Agent24.Application.Auth;

/// <summary>
/// Délai avant de pouvoir redemander un code d'activation, tel que l'écran l'affiche. Le SERVEUR impose le délai
/// (ActivationCodePolicy.ResendCooldown, vérifié par le service d'activation) : ici, seulement du calcul et du texte.
/// auth.js reprend le même format « m:ss » et le même arrondi (voir son commentaire) : toute modification doit être répercutée.
/// </summary>
public static class ActivationCountdown
{
    /// <summary>Temps restant jusqu'à <paramref name="availableAt"/> ; zéro si le renvoi est possible dès maintenant (ou sans date).</summary>
    public static TimeSpan Remaining(DateTimeOffset? availableAt, DateTimeOffset now) =>
        availableAt is { } at && at > now ? at - now : TimeSpan.Zero;

    /// <summary>
    /// « 0:42 » : minutes puis secondes sur deux chiffres. Arrondi à la seconde SUPÉRIEURE : le bouton ne se
    /// réactive jamais avant la fin réelle du délai (41,2 s s'affiche 0:42).
    /// </summary>
    public static string Format(TimeSpan remaining)
    {
        var seconds = CeilingSeconds(remaining);
        return string.Create(CultureInfo.InvariantCulture, $"{seconds / 60}:{seconds % 60:00}");
    }

    /// <summary>
    /// Durée en français pour un message d'attente : « 45 secondes », « 1 minute », « 4 minutes ».
    /// Moins d'une minute : en secondes ; au-delà : en minutes, arrondies au-dessus (on ne dit jamais « réessayez » trop tôt).
    /// Au minimum « 1 seconde » (une attente nulle ou négative n'a pas de sens dans un message).
    /// </summary>
    public static string Describe(TimeSpan wait)
    {
        var seconds = Math.Max(1, CeilingSeconds(wait));
        if (seconds < 60)
            return seconds == 1 ? "1 seconde" : $"{seconds} secondes";

        var minutes = (seconds + 59) / 60;
        return minutes == 1 ? "1 minute" : $"{minutes} minutes";
    }

    /// <summary>Instant au format ISO 8601 UTC avec trois décimales, lu par auth.js (data-retry-at) : toutes les versions de Date.parse l'acceptent.</summary>
    public static string ToIso(DateTimeOffset instant) =>
        instant.UtcDateTime.ToString("yyyy-MM-dd'T'HH:mm:ss.fff'Z'", CultureInfo.InvariantCulture);

    private static int CeilingSeconds(TimeSpan span) =>
        (int)Math.Ceiling(Math.Max(0, span.TotalSeconds));
}
