using Microsoft.AspNetCore.Hosting;
using Testcontainers.Minio;

namespace Api.Tests;

/// <summary>
/// Extends the Postgres-backed factory with a disposable MinIO container so the
/// media pipeline runs against real object storage, including startup bucket
/// provisioning. Own collection: only storage tests pay for the extra container.
/// </summary>
public sealed class MinioApiFactory : PostgresApiFactory
{
    private const string AccessKey = "etiki-tests";
    private const string SecretKey = "etiki-tests-secret";

    // Same image the dev and staging compose files run.
    private readonly MinioContainer _minio = new MinioBuilder("minio/minio:latest")
        .WithUsername(AccessKey)
        .WithPassword(SecretKey)
        .Build();

    /// <summary>Direct MinIO endpoint, for asserting bucket access from outside the API.</summary>
    public string S3Endpoint => _minio.GetConnectionString().TrimEnd('/');

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        base.ConfigureWebHost(builder);
        builder.UseSetting("S3:Endpoint", S3Endpoint);
        builder.UseSetting("S3:AccessKey", AccessKey);
        builder.UseSetting("S3:SecretKey", SecretKey);
    }

    protected override Task StartContainersAsync() =>
        Task.WhenAll(base.StartContainersAsync(), _minio.StartAsync());

    protected override async Task DisposeContainersAsync()
    {
        await base.DisposeContainersAsync();
        await _minio.DisposeAsync();
    }
}

[CollectionDefinition(Name)]
public sealed class MinioCollection : ICollectionFixture<MinioApiFactory>
{
    public const string Name = "minio";
}
