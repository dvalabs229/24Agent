using System.Security.Cryptography;
using DvaLabs.Agent24.Application.Abstractions;
using DvaLabs.Agent24.Application.Media;
using DvaLabs.Agent24.Infrastructure.Options;
using Microsoft.Extensions.Options;

namespace DvaLabs.Agent24.Infrastructure.Media;

/// <summary>
/// Stockage sur disque (développement, petits déploiements). Chemin = racine/tenant/année/mois/identifiant aléatoire.extension :
/// aucune partie du chemin ne vient de l'utilisateur (ni nom de fichier, ni extension, ni type brut). Sans état : singleton.
/// </summary>
public sealed class LocalFileMediaStorage : IMediaStorage
{
    private const int BufferSize = 81920;

    private readonly MediaOptions _options;
    private readonly TimeProvider _time;
    private readonly string _root;
    private readonly string _rootPrefix;

    public LocalFileMediaStorage(IOptions<MediaOptions> options, TimeProvider time)
    {
        _options = options.Value;
        _time = time;
        if (string.IsNullOrWhiteSpace(_options.RootPath))
            throw new InvalidOperationException("Media:RootPath est manquant.");

        _root = Path.TrimEndingDirectorySeparator(Path.GetFullPath(_options.RootPath));
        _rootPrefix = _root + Path.DirectorySeparatorChar;
    }

    public async Task<string> SaveAsync(Guid tenantId, Stream content, string mimeType, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(content);
        if (tenantId == Guid.Empty)
            throw new ArgumentException("Le tenant est obligatoire.", nameof(tenantId));

        var info = _options.Resolve(mimeType)
            ?? throw new MediaStorageException(MediaRejection.UnsupportedType, "Type de fichier non autorisé.");
        var max = _options.MaxBytesFor(info.Category);

        // Refus anticipé quand la taille est connue : rien n'est écrit.
        if (content.CanSeek && content.Length > max)
            throw new MediaStorageException(MediaRejection.TooLarge, "Fichier trop volumineux.");

        var now = _time.GetUtcNow();
        var id = Convert.ToHexString(RandomNumberGenerator.GetBytes(16)).ToLowerInvariant();
        var key = MediaKey.Build(tenantId, now.Year, now.Month, id, info.Extension);
        var path = ResolvePath(key);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);

        // Écriture dans un fichier temporaire (« .part », jamais une clé valide) puis renommage : une lecture ne voit
        // jamais un fichier à moitié écrit, et un refus ne laisse rien derrière lui.
        var temp = path + ".part";
        try
        {
            long total = 0;
            await using (var output = new FileStream(temp, FileMode.CreateNew, FileAccess.Write, FileShare.None,
                             BufferSize, FileOptions.Asynchronous))
            {
                var buffer = new byte[BufferSize];
                int read;
                while ((read = await content.ReadAsync(buffer, ct)) > 0)
                {
                    total += read;
                    // La taille annoncée peut mentir (flux sans longueur) : la limite se contrôle aussi pendant la copie.
                    if (total > max)
                        throw new MediaStorageException(MediaRejection.TooLarge, "Fichier trop volumineux.");
                    await output.WriteAsync(buffer.AsMemory(0, read), ct);
                }
            }

            if (total == 0)
                throw new MediaStorageException(MediaRejection.Empty, "Fichier vide.");

            File.Move(temp, path);
            return key;
        }
        catch
        {
            TryDelete(temp);
            throw;
        }
    }

    public Task<Stream?> OpenReadAsync(string key, CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        var path = ResolvePath(key);
        try
        {
            Stream stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read, 4096, FileOptions.Asynchronous);
            return Task.FromResult<Stream?>(stream);
        }
        catch (FileNotFoundException)
        {
            return Task.FromResult<Stream?>(null);
        }
        catch (DirectoryNotFoundException)
        {
            return Task.FromResult<Stream?>(null);
        }
    }

    public Task DeleteAsync(string key, CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        TryDelete(ResolvePath(key));
        return Task.CompletedTask;
    }

    /// <summary>
    /// Clé → chemin disque. Deux barrières : la clé doit avoir exactement la forme produite par <see cref="SaveAsync"/>
    /// (le chemin est reconstruit depuis ses parties analysées, jamais depuis le texte reçu), puis le chemin final doit
    /// rester sous la racine.
    /// </summary>
    private string ResolvePath(string key)
    {
        if (!MediaKey.TryParse(key, out var parts) || MediaTypes.FindByExtension(parts.Extension) is null)
            throw new MediaStorageException(MediaRejection.InvalidKey, "Clé de fichier invalide.");

        var full = Path.GetFullPath(Path.Combine(
            _root,
            parts.TenantId.ToString("N"),
            parts.Year.ToString("D4", System.Globalization.CultureInfo.InvariantCulture),
            parts.Month.ToString("D2", System.Globalization.CultureInfo.InvariantCulture),
            $"{parts.Id}.{parts.Extension}"));

        var comparison = OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;
        if (!full.StartsWith(_rootPrefix, comparison))
            throw new MediaStorageException(MediaRejection.InvalidKey, "Clé de fichier invalide.");

        return full;
    }

    private static void TryDelete(string path)
    {
        try
        {
            File.Delete(path);
        }
        catch (DirectoryNotFoundException)
        {
            // Rien à supprimer.
        }
        catch (IOException)
        {
            // Nettoyage au mieux : ne masque pas l'erreur d'origine.
        }
    }
}
