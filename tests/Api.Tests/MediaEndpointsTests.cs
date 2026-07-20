using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using Api.Domain;
using Api.Modules.Ops;
using FluentAssertions;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Http.Features;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using SixLabors.ImageSharp;
using SixLabors.ImageSharp.PixelFormats;

namespace Api.Tests;

[Collection(MinioCollection.Name)]
public class MediaEndpointsTests(MinioApiFactory factory)
{
    private record AuthResult(string AccessToken);

    [Fact]
    public async Task UploadImage_ShouldProduceWebpVariants_ReadableAnonymouslyFromMediaBucket()
    {
        using var client = CreateClient();
        var token = await LoginAsync(client, PostgresApiFactory.AdminEmail, PostgresApiFactory.AdminPassword);

        var png = await CreatePngAsync(1200, 800);
        var response = await SendUploadAsync(
            client, token, "/api/v1/admin/media/images", png, "photo.png", "image/png");
        response.StatusCode.Should().Be(HttpStatusCode.OK);
        var upload = (await response.Content.ReadFromJsonAsync<ImageUploadResponse>())!;

        // Variant keys are the fixed breakpoint names, so consumers can derive
        // them from the original key alone; the 1600 breakpoint of this
        // 1200-pixel source carries the source-width rendition.
        upload.Variants.Select(v => v.Width).Should().Equal(400, 800, 1600);
        var imageSetPrefix = upload.OriginalKey[..(upload.OriginalKey.LastIndexOf('/') + 1)];
        upload.Variants.Select(v => v.Key).Should().Equal(
            $"{imageSetPrefix}400.webp", $"{imageSetPrefix}800.webp", $"{imageSetPrefix}1600.webp");

        // Media objects are public web assets: no credentials, no signing.
        using var anonymous = new HttpClient();
        foreach (var variant in upload.Variants)
        {
            var bytes = await anonymous.GetByteArrayAsync($"{factory.S3Endpoint}/media/{variant.Key}");
            bytes[..4].Should().Equal("RIFF"u8.ToArray());
            bytes[8..12].Should().Equal("WEBP"u8.ToArray());
        }

        var original = await anonymous.GetByteArrayAsync($"{factory.S3Endpoint}/media/{upload.OriginalKey}");
        original.Should().Equal(png);
    }

    [Fact]
    public async Task UploadImage_ShouldReject_WhenContentDoesNotMatchExtension()
    {
        using var client = CreateClient();
        var token = await LoginAsync(client, PostgresApiFactory.AdminEmail, PostgresApiFactory.AdminPassword);

        var response = await SendUploadAsync(
            client, token, "/api/v1/admin/media/images",
            "definitely not an image"u8.ToArray(), "notes.png", "image/png");

        response.StatusCode.Should().Be(HttpStatusCode.BadRequest);
    }

    [Fact]
    public async Task UploadDocument_ShouldBeUnreachableWithoutSignedUrl()
    {
        using var client = CreateClient();
        var token = await LoginAsync(client, PostgresApiFactory.AdminEmail, PostgresApiFactory.AdminPassword);

        var pdf = "%PDF-1.4\n1 0 obj\n<< >>\nendobj\ntrailer\n<< >>\n%%EOF"u8.ToArray();
        var response = await SendUploadAsync(
            client, token, "/api/v1/admin/docs", pdf, "identity.pdf", "application/pdf");
        response.StatusCode.Should().Be(HttpStatusCode.OK);
        var upload = (await response.Content.ReadFromJsonAsync<DocumentUploadResponse>())!;

        // Direct unauthenticated access to the private bucket must fail…
        using var anonymous = new HttpClient();
        var direct = await anonymous.GetAsync($"{factory.S3Endpoint}/docs/{upload.Key}");
        direct.StatusCode.Should().Be(HttpStatusCode.Forbidden);

        // …while the admin-issued signed URL serves the document.
        var signedRequest = new HttpRequestMessage(
            HttpMethod.Get, $"/api/v1/admin/docs/url?key={Uri.EscapeDataString(upload.Key)}");
        signedRequest.Headers.Authorization = new("Bearer", token);
        var signedResponse = await client.SendAsync(signedRequest);
        signedResponse.StatusCode.Should().Be(HttpStatusCode.OK);
        var signed = (await signedResponse.Content.ReadFromJsonAsync<SignedUrlResponse>())!;

        var viaSignedUrl = await anonymous.GetByteArrayAsync(signed.Url);
        viaSignedUrl.Should().Equal(pdf);
    }

    [Fact]
    public async Task UploadDocument_ShouldRejectTruncatedPdf_AfterMagicBytesMatch()
    {
        using var client = CreateClient();
        var token = await LoginAsync(client, PostgresApiFactory.AdminEmail, PostgresApiFactory.AdminPassword);

        var response = await SendUploadAsync(
            client,
            token,
            "/api/v1/admin/docs",
            "%PDF-1.7\ntruncated"u8.ToArray(),
            "identity.pdf",
            "application/pdf");

        response.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        (await response.Content.ReadAsStringAsync()).Should().Contain("end-of-file marker");
    }

    [Fact]
    public async Task UploadDocument_ShouldRejectUndecodableImage_AfterMagicBytesMatch()
    {
        using var client = CreateClient();
        var token = await LoginAsync(client, PostgresApiFactory.AdminEmail, PostgresApiFactory.AdminPassword);

        var response = await SendUploadAsync(
            client,
            token,
            "/api/v1/admin/docs",
            [0xFF, 0xD8, 0xFF, 0xE0, 0x00, 0x10, 0x4A, 0x46, 0x49, 0x46, 0x00, 0x01],
            "identity.jpg",
            "image/jpeg");

        response.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        (await response.Content.ReadAsStringAsync()).Should().Contain("decodable image");
    }

    [Fact]
    public async Task Upload_ShouldRejectMultipartBodyBeforeBuffering_WhenRequestIsOversized()
    {
        using var client = CreateClient();
        var token = await LoginAsync(client, PostgresApiFactory.AdminEmail, PostgresApiFactory.AdminPassword);
        var limit = factory.Services.GetRequiredService<IOptions<FormOptions>>()
            .Value.MultipartBodyLengthLimit;
        var file = new ByteArrayContent([0x00]);
        using var request = new HttpRequestMessage(HttpMethod.Post, "/api/v1/admin/docs")
        {
            Content = new MultipartFormDataContent { { file, "file", "identity.pdf" } },
        };
        request.Content.Headers.ContentLength = limit + 1;
        request.Headers.Authorization = new("Bearer", token);

        var response = await client.SendAsync(request);

        response.StatusCode.Should().Be(HttpStatusCode.RequestEntityTooLarge);
        response.Content.Headers.ContentType!.MediaType.Should().Be("application/problem+json");
    }

    [Fact]
    public async Task MediaEndpoints_ShouldRejectAnonymousCallers()
    {
        using var client = CreateClient();

        var upload = await SendUploadAsync(
            client, token: null, "/api/v1/admin/media/images",
            await CreatePngAsync(10, 10), "photo.png", "image/png");
        upload.StatusCode.Should().Be(HttpStatusCode.Unauthorized);

        var signedUrl = await client.GetAsync("/api/v1/admin/docs/url?key=driver-docs/x.pdf");
        signedUrl.StatusCode.Should().Be(HttpStatusCode.Unauthorized);
    }

    [Fact]
    public async Task MediaEndpoints_ShouldRejectNonAdminRoles()
    {
        const string email = "traveler-media@example.test";
        const string password = "Traveler#Pass1";
        await CreateVerifiedUserInRole(email, password, RoleNames.Traveler);

        using var client = CreateClient();
        var token = await LoginAsync(client, email, password);

        var response = await SendUploadAsync(
            client, token, "/api/v1/admin/media/images",
            await CreatePngAsync(10, 10), "photo.png", "image/png");

        response.StatusCode.Should().Be(HttpStatusCode.Forbidden);
    }

    private HttpClient CreateClient() => factory.CreateClient(new WebApplicationFactoryClientOptions
    {
        BaseAddress = new Uri("https://localhost"),
        HandleCookies = false,
    });

    private static async Task<string> LoginAsync(HttpClient client, string email, string password)
    {
        var login = await client.PostAsJsonAsync("/api/v1/auth/login", new { email, password, turnstileToken = "verified-token" });
        login.StatusCode.Should().Be(HttpStatusCode.OK);
        return (await login.Content.ReadFromJsonAsync<AuthResult>())!.AccessToken;
    }

    private static Task<HttpResponseMessage> SendUploadAsync(
        HttpClient client, string? token, string path, byte[] bytes, string fileName, string contentType)
    {
        var file = new ByteArrayContent(bytes);
        file.Headers.ContentType = MediaTypeHeaderValue.Parse(contentType);
        var request = new HttpRequestMessage(HttpMethod.Post, path)
        {
            Content = new MultipartFormDataContent { { file, "file", fileName } },
        };
        if (token is not null)
        {
            request.Headers.Authorization = new("Bearer", token);
        }

        return client.SendAsync(request);
    }

    private static async Task<byte[]> CreatePngAsync(int width, int height)
    {
        using var image = new Image<Rgba32>(width, height);
        using var stream = new MemoryStream();
        await image.SaveAsPngAsync(stream);
        return stream.ToArray();
    }

    private async Task CreateVerifiedUserInRole(string email, string password, string role)
    {
        using var scope = factory.Services.CreateScope();
        var userManager = scope.ServiceProvider.GetRequiredService<UserManager<AppUser>>();
        var user = new AppUser { UserName = email, Email = email, EmailConfirmed = true };
        (await userManager.CreateAsync(user, password)).Succeeded.Should().BeTrue();
        (await userManager.AddToRoleAsync(user, role)).Succeeded.Should().BeTrue();
    }
}
