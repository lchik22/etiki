namespace Api.Infrastructure.Storage;

/// <summary>
/// S3-compatible object storage configuration (MinIO in dev/staging). An empty
/// endpoint disables object storage: the host still starts, and media endpoints
/// fail at first use instead of blocking unrelated work.
/// </summary>
public sealed class S3Options
{
    public const string SectionName = "S3";

    /// <summary>S3-compatible endpoint URL, e.g. http://localhost:9000.</summary>
    public string Endpoint { get; set; } = string.Empty;

    public string AccessKey { get; set; } = string.Empty;

    public string SecretKey { get; set; } = string.Empty;

    /// <summary>Bucket for public web assets (route/place/vehicle/driver photos); public-read.</summary>
    public string MediaBucket { get; set; } = "media";

    /// <summary>Bucket for private documents (KYC, agreements); readable only via short-lived signed URLs.</summary>
    public string DocsBucket { get; set; } = "docs";

    public long MaxImageUploadBytes { get; set; } = 10 * 1024 * 1024;

    public long MaxDocumentUploadBytes { get; set; } = 20 * 1024 * 1024;

    public int SignedUrlLifetimeMinutes { get; set; } = 5;

    public bool IsConfigured => !string.IsNullOrWhiteSpace(Endpoint);
}
