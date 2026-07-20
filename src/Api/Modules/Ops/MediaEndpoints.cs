using Api.Infrastructure.Storage;
using Api.Modules.Identity;
using Microsoft.Extensions.Options;
using SixLabors.ImageSharp;

namespace Api.Modules.Ops;

public record ImageVariantResponse(int Width, string Key);

public record ImageUploadResponse(string OriginalKey, IReadOnlyList<ImageVariantResponse> Variants);

public record DocumentUploadResponse(string Key);

public record SignedUrlResponse(string Url, DateTime ExpiresAtUtc);

public static class MediaEndpoints
{
    public static IEndpointRouteBuilder MapMediaEndpoints(this IEndpointRouteBuilder app)
    {
        var group = app.MapGroup("/api/v1/admin").RequireAuthorization(AuthPolicies.Admin);

        // Uploads authenticate with a bearer token; no cookie carries authority
        // here, so the form antiforgery token would protect nothing.
        group.MapPost("/media/images", UploadImage).DisableAntiforgery();
        group.MapPost("/docs", UploadDocument).DisableAntiforgery();
        group.MapGet("/docs/url", GetDocumentReadUrl);

        return app;
    }

    private static async Task<IResult> UploadImage(
        IFormFile file,
        IObjectStorage storage,
        ImageVariantService imageVariants,
        IOptions<S3Options> options,
        CancellationToken cancellationToken)
    {
        await using var content = file.OpenReadStream();
        var error = await ValidateAsync(
            file, content, UploadRules.ImageExtensions, options.Value.MaxImageUploadBytes, cancellationToken);
        if (error is not null)
        {
            return UploadRejected(error);
        }

        List<ImageVariant> variants;
        try
        {
            variants = await imageVariants.CreateVariantsAsync(content, cancellationToken);
        }
        catch (ImageFormatException)
        {
            // Sniffing passed but the body is still not a decodable image.
            return UploadRejected("File is not a decodable image.");
        }

        var id = Guid.NewGuid().ToString("n");
        var extension = Path.GetExtension(file.FileName).ToLowerInvariant();

        // The original is kept unmodified so variants can be regenerated (new
        // widths, better encoders) without re-collecting photos.
        var originalKey = $"images/{id}/original{extension}";
        content.Position = 0;
        await storage.UploadAsync(
            options.Value.MediaBucket, originalKey, content,
            UploadRules.ContentTypeFor(file.FileName), cancellationToken);

        var variantResponses = new List<ImageVariantResponse>();
        foreach (var variant in variants)
        {
            using (variant)
            {
                var key = $"images/{id}/{variant.Width}.webp";
                await storage.UploadAsync(
                    options.Value.MediaBucket, key, variant.Content, "image/webp", cancellationToken);
                variantResponses.Add(new ImageVariantResponse(variant.Width, key));
            }
        }

        return TypedResults.Ok(new ImageUploadResponse(originalKey, variantResponses));
    }

    private static async Task<IResult> UploadDocument(
        IFormFile file,
        IObjectStorage storage,
        IOptions<S3Options> options,
        CancellationToken cancellationToken)
    {
        await using var content = file.OpenReadStream();
        var error = await ValidateAsync(
            file, content, UploadRules.DocumentExtensions, options.Value.MaxDocumentUploadBytes, cancellationToken);
        if (error is not null)
        {
            return UploadRejected(error);
        }

        var structureError = await ValidateDocumentStructureAsync(
            file.FileName,
            content,
            cancellationToken);
        if (structureError is not null)
        {
            return UploadRejected(structureError);
        }

        var extension = Path.GetExtension(file.FileName).ToLowerInvariant();
        var key = $"driver-docs/{Guid.NewGuid():n}{extension}";
        await storage.UploadAsync(
            options.Value.DocsBucket, key, content,
            UploadRules.ContentTypeFor(file.FileName), cancellationToken);

        return TypedResults.Ok(new DocumentUploadResponse(key));
    }

    private static async Task<IResult> GetDocumentReadUrl(
        string key, IObjectStorage storage, IOptions<S3Options> options)
    {
        if (string.IsNullOrWhiteSpace(key))
        {
            return TypedResults.Problem(
                title: "Query parameter 'key' is required.",
                statusCode: StatusCodes.Status400BadRequest);
        }

        var lifetime = TimeSpan.FromMinutes(options.Value.SignedUrlLifetimeMinutes);
        var expiresAtUtc = DateTime.UtcNow.Add(lifetime);
        var url = await storage.GetSignedReadUrlAsync(options.Value.DocsBucket, key, lifetime);
        return TypedResults.Ok(new SignedUrlResponse(url, expiresAtUtc));
    }

    private static async Task<string?> ValidateAsync(
        IFormFile file,
        Stream content,
        string[] allowedExtensions,
        long maxBytes,
        CancellationToken cancellationToken)
    {
        var header = new byte[UploadRules.HeaderLength];
        var read = await content.ReadAtLeastAsync(
            header, header.Length, throwOnEndOfStream: false, cancellationToken);
        content.Position = 0;
        return UploadRules.Validate(
            file.FileName, file.Length, header.AsSpan(0, read), allowedExtensions, maxBytes);
    }

    private static IResult UploadRejected(string detail) =>
        TypedResults.Problem(
            title: "Upload rejected.", detail: detail, statusCode: StatusCodes.Status400BadRequest);

    private static async Task<string?> ValidateDocumentStructureAsync(
        string fileName,
        Stream content,
        CancellationToken cancellationToken)
    {
        var extension = Path.GetExtension(fileName).ToLowerInvariant();
        if (extension == ".pdf")
        {
            var tailLength = (int)Math.Min(1024, content.Length);
            var tail = new byte[tailLength];
            content.Position = content.Length - tailLength;
            await content.ReadExactlyAsync(tail, cancellationToken);
            content.Position = 0;
            return tail.AsSpan().IndexOf("%%EOF"u8) >= 0
                ? null
                : "PDF file has no end-of-file marker.";
        }

        try
        {
            content.Position = 0;
            var image = await Image.IdentifyAsync(content, cancellationToken);
            content.Position = 0;
            return image is null ? "File is not a decodable image." : null;
        }
        catch (ImageFormatException)
        {
            content.Position = 0;
            return "File is not a decodable image.";
        }
    }
}
