using Amazon.S3;
using Amazon.S3.Model;
using Microsoft.Extensions.Options;

namespace Api.Infrastructure.Storage;

public sealed class S3ObjectStorage(IAmazonS3 client, IOptions<S3Options> options) : IObjectStorage
{
    private readonly S3Options _options = options.Value;

    public async Task UploadAsync(
        string bucket,
        string key,
        Stream content,
        string contentType,
        CancellationToken cancellationToken = default)
    {
        await client.PutObjectAsync(
            new PutObjectRequest
            {
                BucketName = bucket,
                Key = key,
                InputStream = content,
                ContentType = contentType,
                // The caller owns the stream (it may upload the same content again).
                AutoCloseStream = false,
            },
            cancellationToken);
    }

    public Task<string> GetSignedReadUrlAsync(string bucket, string key, TimeSpan lifetime)
    {
        return client.GetPreSignedURLAsync(new GetPreSignedUrlRequest
        {
            BucketName = bucket,
            Key = key,
            Verb = HttpVerb.GET,
            Expires = DateTime.UtcNow.Add(lifetime),
            // The SDK presigns for https by default; local/in-network MinIO is plain http.
            Protocol = _options.Endpoint.StartsWith("http://", StringComparison.OrdinalIgnoreCase)
                ? Protocol.HTTP
                : Protocol.HTTPS,
        });
    }

    public async Task DeleteAllVersionsAsync(
        string bucket,
        string key,
        CancellationToken cancellationToken = default)
    {
        var versioning = await client.GetBucketVersioningAsync(
            new GetBucketVersioningRequest { BucketName = bucket },
            cancellationToken);
        if (versioning.VersioningConfig?.Status != VersionStatus.Enabled)
        {
            throw new InvalidOperationException(
                "Permanent object deletion requires versioning to be enabled on the bucket.");
        }

        string? keyMarker = null;
        string? versionIdMarker = null;
        var versions = new List<KeyVersion>();
        do
        {
            var response = await client.ListVersionsAsync(
                new ListVersionsRequest
                {
                    BucketName = bucket,
                    Prefix = key,
                    KeyMarker = keyMarker,
                    VersionIdMarker = versionIdMarker,
                },
                cancellationToken);
            versions.AddRange(response.Versions?
                    .Where(version => version.Key == key)
                    .Select(version => new KeyVersion
                    {
                        Key = version.Key,
                        VersionId = version.VersionId,
                    })
                ?? []);

            keyMarker = response.NextKeyMarker;
            versionIdMarker = response.NextVersionIdMarker;
            if (response.IsTruncated == true && string.IsNullOrEmpty(keyMarker))
            {
                throw new InvalidOperationException("Version listing was truncated without a continuation marker.");
            }
        }
        while (!string.IsNullOrEmpty(keyMarker));

        foreach (var batch in versions.Chunk(1000))
        {
            var deletion = await client.DeleteObjectsAsync(
                new DeleteObjectsRequest
                {
                    BucketName = bucket,
                    Objects = [.. batch],
                    Quiet = true,
                },
                cancellationToken);
            if (deletion.DeleteErrors is { Count: > 0 })
            {
                throw new InvalidOperationException(
                    $"Object storage rejected {deletion.DeleteErrors.Count} version deletions.");
            }
        }
    }

    public async Task EnsureBucketsAsync(CancellationToken cancellationToken = default)
    {
        await CreateBucketIfMissingAsync(_options.MediaBucket, cancellationToken);
        await CreateBucketIfMissingAsync(_options.DocsBucket, cancellationToken);

        // Media objects are web assets fetched directly by browsers (fronted by
        // Cloudflare in real environments). Docs gets no policy: private, signed
        // URLs only.
        await client.PutBucketPolicyAsync(
            new PutBucketPolicyRequest
            {
                BucketName = _options.MediaBucket,
                Policy = $$"""
                    {
                      "Version": "2012-10-17",
                      "Statement": [
                        {
                          "Effect": "Allow",
                          "Principal": { "AWS": ["*"] },
                          "Action": ["s3:GetObject"],
                          "Resource": ["arn:aws:s3:::{{_options.MediaBucket}}/*"]
                        }
                      ]
                    }
                    """,
            },
            cancellationToken);
    }

    private async Task CreateBucketIfMissingAsync(string bucket, CancellationToken cancellationToken)
    {
        try
        {
            await client.PutBucketAsync(bucket, cancellationToken);
        }
        catch (AmazonS3Exception ex) when (ex.ErrorCode is "BucketAlreadyOwnedByYou" or "BucketAlreadyExists")
        {
            // Already provisioned; creation is idempotent by design.
        }
    }
}
