using System.Net;
using System.Net.Http.Headers;
using DvaLabs.Agent24.Application.Abstractions;
using DvaLabs.Agent24.Application.Media;
using DvaLabs.Agent24.Web.Tests.Support;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.DependencyInjection;

namespace DvaLabs.Agent24.Web.Tests;

/// <summary>GET /media/{jeton} (LA-3b) : tout vient du jeton, aucun cookie de connexion n'est présenté.</summary>
public sealed class MediaEndpointTests(Agent24WebFactory factory) : IClassFixture<Agent24WebFactory>
{
    private static readonly Guid TenantA = Guid.Parse("11111111-1111-1111-1111-111111111111");
    private static readonly Guid TenantB = Guid.Parse("22222222-2222-2222-2222-222222222222");

    private static HttpClient NewClient(Agent24WebFactory f) => f.CreateClient(new WebApplicationFactoryClientOptions
    {
        AllowAutoRedirect = false,
        BaseAddress = new Uri("https://localhost"),
        HandleCookies = false, // aucune session : le jeton seul doit suffire
    });

    private static async Task<string> SaveAsync(Agent24WebFactory f, Guid tenant, byte[] content, string mime) =>
        await f.Services.GetRequiredService<IMediaStorage>().SaveAsync(tenant, new MemoryStream(content), mime);

    private static string Token(Agent24WebFactory f, Guid tenant, string key) =>
        f.Services.GetRequiredService<IMediaUrlSigner>().CreateToken(tenant, key);

    // --- Nominal ---

    [Fact]
    public async Task A_valid_token_serves_the_file_with_its_type_and_the_protective_headers()
    {
        var content = new byte[] { 0x89, 0x50, 0x4E, 0x47, 1, 2, 3, 4 };
        var key = await SaveAsync(factory, TenantA, content, "image/png");
        using var client = NewClient(factory);

        using var response = await client.GetAsync(MediaRoutes.UrlFor(Token(factory, TenantA, key)));

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal("image/png", response.Content.Headers.ContentType?.MediaType);
        Assert.Equal(content, await response.Content.ReadAsByteArrayAsync());
        Assert.Equal("nosniff", Header(response, "X-Content-Type-Options"));
        var cache = Header(response, "Cache-Control");
        Assert.Contains("private", cache);
        Assert.Contains("max-age=60", cache);
        Assert.DoesNotContain("public", cache);
        Assert.Equal("no-referrer", Header(response, "Referrer-Policy"));
        Assert.Contains("sandbox", Header(response, "Content-Security-Policy"));
        Assert.Null(response.Content.Headers.ContentDisposition); // image : affichée, pas téléchargée
        Assert.False(response.Headers.Contains("Set-Cookie"));
    }

    [Fact]
    public async Task A_document_is_downloaded_under_a_neutral_name()
    {
        var key = await SaveAsync(factory, TenantA, [1, 2, 3], "application/pdf");
        Assert.True(MediaKey.TryParse(key, out var parts));
        using var client = NewClient(factory);

        using var response = await client.GetAsync(MediaRoutes.UrlFor(Token(factory, TenantA, key)));

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal("application/pdf", response.Content.Headers.ContentType?.MediaType);
        var disposition = response.Content.Headers.ContentDisposition;
        Assert.NotNull(disposition);
        Assert.Equal("attachment", disposition!.DispositionType);
        Assert.Equal($"{parts!.Id}.pdf", disposition.FileName?.Trim('"'));
    }

    [Fact]
    public async Task An_audio_file_supports_byte_ranges()
    {
        var key = await SaveAsync(factory, TenantA, [10, 11, 12, 13, 14, 15, 16, 17], "audio/ogg; codecs=opus");
        using var client = NewClient(factory);
        using var request = new HttpRequestMessage(HttpMethod.Get, MediaRoutes.UrlFor(Token(factory, TenantA, key)));
        request.Headers.Range = new RangeHeaderValue(0, 3);

        using var response = await client.SendAsync(request);

        Assert.Equal(HttpStatusCode.PartialContent, response.StatusCode);
        Assert.Equal("audio/ogg", response.Content.Headers.ContentType?.MediaType);
        Assert.Equal(new byte[] { 10, 11, 12, 13 }, await response.Content.ReadAsByteArrayAsync());
    }

    // --- Refus ---

    [Fact]
    public async Task A_tampered_token_is_a_404()
    {
        var key = await SaveAsync(factory, TenantA, [1, 2, 3], "image/png");
        var token = Token(factory, TenantA, key);
        var chars = token.ToCharArray();
        chars[12] = chars[12] == 'A' ? 'B' : 'A';
        using var client = NewClient(factory);

        using var response = await client.GetAsync(MediaRoutes.UrlFor(new string(chars)));

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
    }

    [Theory]
    [InlineData("n-importe-quoi")]
    [InlineData("abc.def")]
    public async Task A_garbage_token_is_a_404(string token)
    {
        using var client = NewClient(factory);

        using var response = await client.GetAsync(MediaRoutes.UrlFor(token));

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
    }

    [Fact]
    public async Task A_token_for_a_deleted_file_is_a_404()
    {
        var storage = factory.Services.GetRequiredService<IMediaStorage>();
        var key = await SaveAsync(factory, TenantA, [1, 2, 3], "image/png");
        var token = Token(factory, TenantA, key);
        await storage.DeleteAsync(key);
        using var client = NewClient(factory);

        using var response = await client.GetAsync(MediaRoutes.UrlFor(token));

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
    }

    [Fact]
    public async Task An_expired_token_is_a_404()
    {
        using var own = new Agent24WebFactory(); // horloge propre : l'avancer ne perturbe pas les autres scénarios
        var key = await SaveAsync(own, TenantA, [1, 2, 3], "image/png");
        var token = Token(own, TenantA, key);
        using var client = NewClient(own);

        using var before = await client.GetAsync(MediaRoutes.UrlFor(token));
        own.Clock.Advance(TimeSpan.FromMinutes(10));
        using var after = await client.GetAsync(MediaRoutes.UrlFor(token));

        Assert.Equal(HttpStatusCode.OK, before.StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, after.StatusCode);
    }

    // --- Tenants ---

    [Fact]
    public async Task A_token_only_opens_the_file_of_its_own_tenant()
    {
        var contentA = new byte[] { 0xAA, 0xAA, 0xAA };
        var contentB = new byte[] { 0xBB, 0xBB, 0xBB };
        var keyA = await SaveAsync(factory, TenantA, contentA, "image/png");
        var keyB = await SaveAsync(factory, TenantB, contentB, "image/png");
        using var client = NewClient(factory);

        using var responseA = await client.GetAsync(MediaRoutes.UrlFor(Token(factory, TenantA, keyA)));
        using var responseB = await client.GetAsync(MediaRoutes.UrlFor(Token(factory, TenantB, keyB)));

        Assert.Equal(contentA, await responseA.Content.ReadAsByteArrayAsync());
        Assert.Equal(contentB, await responseB.Content.ReadAsByteArrayAsync());
        // Et un tenant ne peut pas obtenir de jeton pour la clé d'un autre.
        var signer = factory.Services.GetRequiredService<IMediaUrlSigner>();
        Assert.Throws<ArgumentException>(() => signer.CreateToken(TenantB, keyA));
    }

    private static string Header(HttpResponseMessage response, string name) =>
        response.Headers.TryGetValues(name, out var values) ? string.Join(", ", values) : string.Empty;
}
