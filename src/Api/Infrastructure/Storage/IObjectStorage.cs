namespace Api.Infrastructure.Storage;

/// <summary>
/// Object storage operations used by the modules. Callers pass bucket names from
/// <see cref="S3Options"/>; keys are opaque object paths, never URLs.
/// </summary>
public interface IObjectStorage
{
    Task UploadAsync(
        string bucket,
        string key,
        Stream content,
        string contentType,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Permanently removes every version and delete marker for one exact key.
    /// Used only for policy-mandated deletion from a versioned private bucket.
    /// </summary>
    Task DeleteAllVersionsAsync(
        string bucket,
        string key,
        CancellationToken cancellationToken = default);

    /// <summary>Time-limited presigned GET URL — the only read path for private buckets.</summary>
    Task<string> GetSignedReadUrlAsync(string bucket, string key, TimeSpan lifetime);

    /// <summary>
    /// Idempotently creates the media and docs buckets and applies the public-read
    /// policy to media. Run at startup alongside migrations.
    /// </summary>
    Task EnsureBucketsAsync(CancellationToken cancellationToken = default);
}
