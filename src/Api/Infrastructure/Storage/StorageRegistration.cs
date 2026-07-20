using Amazon.S3;
using Api.Infrastructure.Uploads;
using Microsoft.AspNetCore.Http.Features;
using Microsoft.Extensions.Options;

namespace Api.Infrastructure.Storage;

public static class StorageRegistration
{
    public static IServiceCollection AddObjectStorage(this IServiceCollection services)
    {
        services.AddOptions<S3Options>()
            .BindConfiguration(S3Options.SectionName)
            .Validate(
                options => options.MaxImageUploadBytes > 0
                    && options.MaxDocumentUploadBytes > 0
                    && options.SignedUrlLifetimeMinutes > 0,
                "S3 upload limits and signed URL lifetime must be positive.")
            .ValidateOnStart();

        // ASP.NET parses multipart form data before endpoint handlers see an
        // IFormFile. Bound that parser itself so an oversized body cannot be
        // buffered first and rejected only by the handler's per-file check.
        services.AddOptions<FormOptions>()
            .Configure<IOptions<S3Options>>((form, storage) =>
            {
                var largestAcceptedBody = Math.Max(
                    Math.Max(
                        storage.Value.MaxImageUploadBytes,
                        storage.Value.MaxDocumentUploadBytes),
                    MultipartUploadLimits.CatalogImportTotalBytes);
                form.MultipartBodyLengthLimit = checked(
                    largestAcceptedBody + MultipartUploadLimits.FramingAllowanceBytes);
            });

        // Constructed lazily so hosts without object storage configured (design-time
        // tooling, pipeline-level tests) still start; resolving storage without an
        // endpoint is a configuration error surfaced at first use.
        services.AddSingleton<IAmazonS3>(serviceProvider =>
        {
            var options = serviceProvider.GetRequiredService<IOptions<S3Options>>().Value;
            if (!options.IsConfigured)
            {
                throw new InvalidOperationException("S3:Endpoint is not configured.");
            }

            return new AmazonS3Client(
                options.AccessKey,
                options.SecretKey,
                new AmazonS3Config
                {
                    ServiceURL = options.Endpoint,
                    // MinIO addresses buckets by path, not virtual host.
                    ForcePathStyle = true,
                    AuthenticationRegion = "us-east-1",
                });
        });
        services.AddSingleton<IObjectStorage, S3ObjectStorage>();

        return services;
    }
}
