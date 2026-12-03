using System.Text.RegularExpressions;
using DvaLabs.Agent24.Application.Abstractions;
using DvaLabs.Agent24.Application.Media;
using DvaLabs.Agent24.Infrastructure.Media;
using DvaLabs.Agent24.Infrastructure.Options;
using MsOptions = Microsoft.Extensions.Options.Options;

namespace DvaLabs.Agent24.Infrastructure.Tests;

/// <summary>Stockage local des médias (LA-3b) : forme des clés, liste blanche, tailles, traversée de répertoire, isolation par tenant.</summary>
public sealed class LocalFileMediaStorageTests : IDisposable
{
    private static readonly Guid TenantA = Guid.Parse("11111111-1111-1111-1111-111111111111");
    private static readonly Guid TenantB = Guid.Parse("22222222-2222-2222-2222-222222222222");

    private readonly string _workspace = Path.Combine(Path.GetTempPath(), "agent24-media-tests-" + Guid.NewGuid().ToString("N"));
    private readonly string _root;
    private readonly FixedTime _time = new(new DateTimeOffset(2026, 12, 3, 10, 0, 0, TimeSpan.Zero));

    public LocalFileMediaStorageTests()
    {
        _root = Path.Combine(_workspace, "media");
        Directory.CreateDirectory(_root);
    }

    public void Dispose()
    {
        try { Directory.Delete(_workspace, recursive: true); }
        catch (IOException) { /* nettoyage au mieux */ }
    }

    private sealed class FixedTime(DateTimeOffset now) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => now;
    }

    /// <summary>Flux sans longueur connue : la limite de taille ne peut se contrôler que pendant la copie.</summary>
    private sealed class NonSeekableStream(byte[] data) : MemoryStream(data)
    {
        public override bool CanSeek => false;
        public override long Length => throw new NotSupportedException();
        public override long Position
        {
            get => throw new NotSupportedException();
            set => throw new NotSupportedException();
        }
    }

    private LocalFileMediaStorage Storage(Action<MediaOptions>? configure = null)
    {
        var options = new MediaOptions { RootPath = _root };
        configure?.Invoke(options);
        return new LocalFileMediaStorage(MsOptions.Create(options), _time);
    }

    private static MemoryStream Bytes(int count, byte fill = 7) => new(Enumerable.Repeat(fill, count).ToArray());

    private int FileCountUnderRoot() => Directory.GetFiles(_root, "*", SearchOption.AllDirectories).Length;

    // --- Nominal ---

    [Fact]
    public async Task A_saved_file_is_read_back_unchanged()
    {
        var storage = Storage();
        var content = new byte[] { 1, 2, 3, 4, 5 };

        var key = await storage.SaveAsync(TenantA, new MemoryStream(content), "image/png");
        await using var stream = await storage.OpenReadAsync(key);

        Assert.NotNull(stream);
        using var copy = new MemoryStream();
        await stream!.CopyToAsync(copy);
        Assert.Equal(content, copy.ToArray());
    }

    [Fact]
    public async Task The_key_is_tenant_year_month_random_id_and_extension_from_the_type()
    {
        var storage = Storage();

        var key = await storage.SaveAsync(TenantA, Bytes(3), "image/jpeg");

        Assert.Matches(new Regex(@"\A11111111111111111111111111111111/2026/12/[0-9a-f]{32}\.jpg\z"), key);
        Assert.True(MediaKey.BelongsToTenant(key, TenantA));
    }

    [Fact]
    public async Task Two_saves_never_share_a_key()
    {
        var storage = Storage();

        var first = await storage.SaveAsync(TenantA, Bytes(3), "image/png");
        var second = await storage.SaveAsync(TenantA, Bytes(3), "image/png");

        Assert.NotEqual(first, second);
    }

    [Fact]
    public async Task Mime_parameters_and_case_are_ignored()
    {
        var storage = Storage();

        var key = await storage.SaveAsync(TenantA, Bytes(3), "Audio/OGG; codecs=opus");

        Assert.EndsWith(".ogg", key);
    }

    [Theory]
    [InlineData("image/webp", ".webp")]
    [InlineData("audio/mpeg", ".mp3")]
    [InlineData("application/pdf", ".pdf")]
    [InlineData("text/csv", ".csv")]
    public async Task Each_allowed_type_gets_its_own_extension(string mime, string extension)
    {
        var storage = Storage();

        var key = await storage.SaveAsync(TenantA, Bytes(3), mime);

        Assert.EndsWith(extension, key);
    }

    [Fact]
    public async Task A_missing_file_reads_as_null_and_deleting_it_is_harmless()
    {
        var storage = Storage();
        var key = await storage.SaveAsync(TenantA, Bytes(3), "image/png");

        await storage.DeleteAsync(key);
        await storage.DeleteAsync(key); // déjà supprimé : sans effet

        Assert.Null(await storage.OpenReadAsync(key));
        // Clé bien formée mais jamais écrite, dans un répertoire qui n'existe pas.
        Assert.Null(await storage.OpenReadAsync($"{TenantB:N}/2020/01/{new string('a', 32)}.png"));
    }

    // --- Liste blanche ---

    [Theory]
    [InlineData("text/html")]
    [InlineData("image/svg+xml")]
    [InlineData("application/javascript")]
    [InlineData("application/x-msdownload")]
    [InlineData("application/octet-stream")]
    [InlineData("image/")]
    [InlineData("")]
    [InlineData("   ")]
    public async Task A_type_outside_the_whitelist_is_refused_and_nothing_is_written(string mime)
    {
        var storage = Storage();

        var error = await Assert.ThrowsAsync<MediaStorageException>(() => storage.SaveAsync(TenantA, Bytes(3), mime));

        Assert.Equal(MediaRejection.UnsupportedType, error.Reason);
        Assert.Equal(0, FileCountUnderRoot());
    }

    [Fact]
    public async Task The_configured_list_can_only_narrow_the_whitelist()
    {
        var storage = Storage(o => o.AllowedMimeTypes = ["image/png"]);

        await storage.SaveAsync(TenantA, Bytes(3), "image/png");
        var error = await Assert.ThrowsAsync<MediaStorageException>(() => storage.SaveAsync(TenantA, Bytes(3), "image/jpeg"));

        Assert.Equal(MediaRejection.UnsupportedType, error.Reason);
    }

    // --- Tailles ---

    [Fact]
    public async Task The_size_limit_depends_on_the_category()
    {
        var storage = Storage(o =>
        {
            o.MaxImageBytes = 10;
            o.MaxAudioBytes = 20;
            o.MaxDocumentBytes = 30;
        });

        // 15 octets : trop pour une image, accepté pour un audio.
        var imageError = await Assert.ThrowsAsync<MediaStorageException>(() => storage.SaveAsync(TenantA, Bytes(15), "image/png"));
        await storage.SaveAsync(TenantA, Bytes(15), "audio/ogg");
        // 25 octets : trop pour un audio, accepté pour un document.
        var audioError = await Assert.ThrowsAsync<MediaStorageException>(() => storage.SaveAsync(TenantA, Bytes(25), "audio/ogg"));
        await storage.SaveAsync(TenantA, Bytes(25), "application/pdf");
        var documentError = await Assert.ThrowsAsync<MediaStorageException>(() => storage.SaveAsync(TenantA, Bytes(31), "application/pdf"));

        Assert.Equal(MediaRejection.TooLarge, imageError.Reason);
        Assert.Equal(MediaRejection.TooLarge, audioError.Reason);
        Assert.Equal(MediaRejection.TooLarge, documentError.Reason);
    }

    [Fact]
    public async Task A_file_exactly_at_the_limit_is_accepted_and_one_byte_more_is_not()
    {
        var storage = Storage(o => o.MaxImageBytes = 10);

        await storage.SaveAsync(TenantA, Bytes(10), "image/png");
        var error = await Assert.ThrowsAsync<MediaStorageException>(() => storage.SaveAsync(TenantA, Bytes(11), "image/png"));

        Assert.Equal(MediaRejection.TooLarge, error.Reason);
    }

    [Fact]
    public async Task A_stream_without_length_is_stopped_during_the_copy_and_leaves_no_file()
    {
        var storage = Storage(o => o.MaxImageBytes = 10);
        var before = FileCountUnderRoot();

        var error = await Assert.ThrowsAsync<MediaStorageException>(
            () => storage.SaveAsync(TenantA, new NonSeekableStream(new byte[100]), "image/png"));

        Assert.Equal(MediaRejection.TooLarge, error.Reason);
        Assert.Equal(before, FileCountUnderRoot()); // ni fichier final ni « .part »
    }

    [Fact]
    public async Task Empty_content_is_refused_and_leaves_no_file()
    {
        var storage = Storage();

        var error = await Assert.ThrowsAsync<MediaStorageException>(() => storage.SaveAsync(TenantA, new MemoryStream(), "image/png"));

        Assert.Equal(MediaRejection.Empty, error.Reason);
        Assert.Equal(0, FileCountUnderRoot());
    }

    [Fact]
    public async Task A_missing_tenant_is_refused()
    {
        var storage = Storage();

        await Assert.ThrowsAsync<ArgumentException>(() => storage.SaveAsync(Guid.Empty, Bytes(3), "image/png"));
    }

    // --- Traversée de répertoire ---

    public static TheoryData<string> HostileKeys() => new()
    {
        "../secret.txt",
        "../../etc/passwd",
        "/etc/passwd",
        @"C:\Windows\win.ini",
        "11111111111111111111111111111111/2026/12/../../../secret.png",
        "11111111111111111111111111111111/2026/12/../../../../secret.png",
        @"11111111111111111111111111111111\2026\12\" + "aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa.png",
        "11111111111111111111111111111111/2026/12/aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa.png/../../x.png",
        "11111111111111111111111111111111/2026/13/aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa.png",
        "11111111111111111111111111111111/2026/12/AAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAA.png",
        "11111111111111111111111111111111/2026/12/aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa.exe",
        "11111111111111111111111111111111/2026/12/aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa",
        "11111111111111111111111111111111/2026/12/secret.png",
        "00000000000000000000000000000000/2026/12/aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa.png",
        "11111111-1111-1111-1111-111111111111/2026/12/aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa.png",
        "",
        "   ",
    };

    [Theory]
    [MemberData(nameof(HostileKeys))]
    public async Task A_malformed_or_hostile_key_is_refused_for_read_and_delete(string key)
    {
        var storage = Storage();
        // Un fichier hors de la racine, que la traversée viserait.
        await File.WriteAllTextAsync(Path.Combine(_workspace, "secret.txt"), "secret");
        await File.WriteAllTextAsync(Path.Combine(_workspace, "secret.png"), "secret");

        var read = await Assert.ThrowsAsync<MediaStorageException>(async () => await storage.OpenReadAsync(key));
        var delete = await Assert.ThrowsAsync<MediaStorageException>(async () => await storage.DeleteAsync(key));

        Assert.Equal(MediaRejection.InvalidKey, read.Reason);
        Assert.Equal(MediaRejection.InvalidKey, delete.Reason);
        Assert.True(File.Exists(Path.Combine(_workspace, "secret.txt")));
        Assert.True(File.Exists(Path.Combine(_workspace, "secret.png")));
    }

    [Fact]
    public async Task Control_characters_and_null_keys_are_refused()
    {
        var storage = Storage();
        var id = new string('a', 32);

        // Saut de ligne final (que « $ » d'une expression régulière accepterait) et octet nul (troncature de chemin).
        await Assert.ThrowsAsync<MediaStorageException>(async () => await storage.OpenReadAsync($"{TenantA:N}/2026/12/{id}.png\n"));
        await Assert.ThrowsAsync<MediaStorageException>(async () => await storage.OpenReadAsync($"{TenantA:N}/2026/12/{id}.png\0.jpg"));
        await Assert.ThrowsAsync<MediaStorageException>(async () => await storage.OpenReadAsync(null!));
    }

    [Fact]
    public async Task Nothing_the_caller_controls_ends_up_in_the_path()
    {
        var storage = Storage();

        // Le seul texte libre de SaveAsync est le type MIME : seul son équivalent de la liste blanche compte.
        var key = await storage.SaveAsync(TenantA, Bytes(3), "image/png; name=../../evil.png");

        var files = Directory.GetFiles(_root, "*", SearchOption.AllDirectories);
        var file = Assert.Single(files);
        Assert.StartsWith(_root + Path.DirectorySeparatorChar, file);
        Assert.DoesNotContain("evil", file);
        Assert.True(MediaKey.TryParse(key, out _));
    }

    // --- Isolation par tenant ---

    [Fact]
    public async Task Each_tenant_has_its_own_directory()
    {
        var storage = Storage();

        var keyA = await storage.SaveAsync(TenantA, Bytes(3), "image/png");
        var keyB = await storage.SaveAsync(TenantB, Bytes(3), "image/png");

        Assert.True(MediaKey.BelongsToTenant(keyA, TenantA));
        Assert.False(MediaKey.BelongsToTenant(keyA, TenantB));
        Assert.True(MediaKey.BelongsToTenant(keyB, TenantB));
        Assert.Single(Directory.GetFiles(Path.Combine(_root, TenantA.ToString("N")), "*", SearchOption.AllDirectories));
        Assert.Single(Directory.GetFiles(Path.Combine(_root, TenantB.ToString("N")), "*", SearchOption.AllDirectories));
    }

    [Fact]
    public void Without_a_root_the_storage_refuses_to_start()
    {
        var options = MsOptions.Create(new MediaOptions { RootPath = "  " });

        Assert.Throws<InvalidOperationException>(() => new LocalFileMediaStorage(options, TimeProvider.System));
    }
}
