using Amazon.S3;
using Amazon.S3.Model;
using Api.Domain;
using Api.Infrastructure;
using Api.Infrastructure.Storage;
using Api.Modules.Compliance;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;

namespace Api.Tests;

[Collection(MinioCollection.Name)]
public class KycRetentionSweepTests(MinioApiFactory factory)
{
    [Fact]
    public async Task Sweep_ShouldReportDryRun_ThenPurgeEveryVersionInRealMode()
    {
        var now = new DateTimeOffset(2026, 7, 22, 8, 0, 0, TimeSpan.Zero);
        var dueKey = $"driver-docs/{Guid.NewGuid():n}.pdf";
        var retainedKey = $"driver-docs/{Guid.NewGuid():n}.pdf";

        await using var scope = factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var storage = scope.ServiceProvider.GetRequiredService<IObjectStorage>();
        var storageOptions = scope.ServiceProvider.GetRequiredService<IOptions<S3Options>>();
        var s3 = scope.ServiceProvider.GetRequiredService<IAmazonS3>();
        await s3.PutBucketVersioningAsync(new PutBucketVersioningRequest
        {
            BucketName = storageOptions.Value.DocsBucket,
            VersioningConfig = new S3BucketVersioningConfig { Status = VersionStatus.Enabled },
        });

        await UploadVersionAsync(storage, storageOptions.Value.DocsBucket, dueKey, "first");
        await UploadVersionAsync(storage, storageOptions.Value.DocsBucket, dueKey, "second");
        await UploadVersionAsync(storage, storageOptions.Value.DocsBucket, retainedKey, "retained");

        var dueDriver = new Driver
        {
            DisplayName = "Retention Due Driver",
            Status = DriverStatus.Offboarded,
            OffboardedAtUtc = now.UtcDateTime.AddMonths(-2),
        };
        var recentDriver = new Driver
        {
            DisplayName = "Retention Future Driver",
            Status = DriverStatus.Offboarded,
            OffboardedAtUtc = now.UtcDateTime.AddMonths(-1).AddDays(1),
        };
        var dueDocument = new DriverDocument
        {
            Driver = dueDriver,
            Type = DriverDocumentType.IdentityDocument,
            FileKey = dueKey,
        };
        var retainedDocument = new DriverDocument
        {
            Driver = recentDriver,
            Type = DriverDocumentType.IdentityDocument,
            FileKey = retainedKey,
        };
        db.AddRange(dueDocument, retainedDocument);
        await db.SaveChangesAsync();

        var dryRun = CreateSweep(db, storage, storageOptions, now, dryRun: true);
        var preview = await dryRun.DeleteExpiredDocumentsAsync();

        preview.Should().Be(new KycRetentionSweepResult(true, true, 1, 0));
        (await db.DriverDocuments.AnyAsync(row => row.Id == dueDocument.Id)).Should().BeTrue();
        (await db.StorageDeletionTombstones.AnyAsync()).Should().BeFalse();

        var real = CreateSweep(db, storage, storageOptions, now, dryRun: false);
        var result = await real.DeleteExpiredDocumentsAsync();

        result.Should().Be(new KycRetentionSweepResult(true, false, 1, 1));
        (await db.DriverDocuments.AnyAsync(row => row.Id == dueDocument.Id)).Should().BeFalse();
        (await db.DriverDocuments.AnyAsync(row => row.Id == retainedDocument.Id)).Should().BeTrue();
        var tombstone = await db.StorageDeletionTombstones.SingleAsync(row => row.ObjectKey == dueKey);
        tombstone.Bucket.Should().Be("docs");
        tombstone.Reason.Should().Be("driver_document_retention");
        tombstone.OffsiteDeletedAtUtc.Should().BeNull();

        var versions = await s3.ListVersionsAsync(new ListVersionsRequest
        {
            BucketName = storageOptions.Value.DocsBucket,
            Prefix = dueKey,
        });
        versions.Versions?.Where(version => version.Key == dueKey).Should().BeEmpty();
    }

    private static KycRetentionSweep CreateSweep(
        AppDbContext db,
        IObjectStorage storage,
        IOptions<S3Options> storageOptions,
        DateTimeOffset now,
        bool dryRun) => new(
            db,
            storage,
            storageOptions,
            Options.Create(new ComplianceOptions
            {
                TermsPolicyVersion = "test",
                PrivacyPolicyVersion = "test",
                KycDocumentRetentionMonths = 1,
                KycRetentionDryRun = dryRun,
                KycRetentionBatchSize = 100,
            }),
            new FixedTimeProvider(now),
            NullLogger<KycRetentionSweep>.Instance);

    private static async Task UploadVersionAsync(
        IObjectStorage storage,
        string bucket,
        string key,
        string value)
    {
        await using var content = new MemoryStream(System.Text.Encoding.UTF8.GetBytes(value));
        await storage.UploadAsync(bucket, key, content, "application/pdf");
    }

    private sealed class FixedTimeProvider(DateTimeOffset now) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => now;
    }
}
