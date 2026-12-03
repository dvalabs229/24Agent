namespace DvaLabs.Agent24.Application.Media;

/// <summary>Adresse de lecture d'un fichier : le jeton signé est le seul élément de l'URL (aucune clé, aucun nom de fichier).</summary>
public static class MediaRoutes
{
    public const string Prefix = "/media";

    public static string UrlFor(string token) => $"{Prefix}/{token}";
}
