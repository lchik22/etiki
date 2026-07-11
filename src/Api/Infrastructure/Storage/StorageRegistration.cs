using Amazon.S3;
using Microsoft.Extensions.Options;

namespace Api.Infrastructure.Storage;

public static class StorageRegistration
{
    public static IServiceCollection AddObjectStorage(this IServiceCollection services)
    {
        services.AddOptions<S3Options>().BindConfiguration(S3Options.SectionName);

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
