using Api.Domain;
using Api.Infrastructure;
using Api.Infrastructure.Storage;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace Api.Modules.Compliance;

public sealed record KycRetentionSweepResult(bool Enabled, bool DryRun, int CandidateCount, int DeletedCount);

public interface IKycRetentionSweep
{
    Task<KycRetentionSweepResult> DeleteExpiredDocumentsAsync(
        CancellationToken cancellationToken = default);
}

public sealed class KycRetentionSweep(
    AppDbContext db,
    IObjectStorage storage,
    IOptions<S3Options> storageOptions,
    IOptions<ComplianceOptions> complianceOptions,
    TimeProvider timeProvider,
    ILogger<KycRetentionSweep> logger) : IKycRetentionSweep
{
    private readonly S3Options _storageOptions = storageOptions.Value;
    private readonly ComplianceOptions _complianceOptions = complianceOptions.Value;

    public async Task<KycRetentionSweepResult> DeleteExpiredDocumentsAsync(
        CancellationToken cancellationToken = default)
    {
        var retentionMonths = _complianceOptions.KycDocumentRetentionMonths;
        if (retentionMonths == 0)
        {
            logger.LogInformation("KYC document retention is disabled because no retention period is configured");
            return new KycRetentionSweepResult(false, _complianceOptions.KycRetentionDryRun, 0, 0);
        }

        var cutoffUtc = timeProvider.GetUtcNow().UtcDateTime.AddMonths(-retentionMonths);
        var due = db.DriverDocuments
            .Where(document =>
                document.Driver.Status == DriverStatus.Offboarded
                && document.Driver.OffboardedAtUtc <= cutoffUtc);

        if (_complianceOptions.KycRetentionDryRun)
        {
            var candidateCount = await due.CountAsync(cancellationToken);
            logger.LogInformation(
                "KYC document retention dry run found {CandidateCount} documents eligible for deletion",
                candidateCount);
            return new KycRetentionSweepResult(true, true, candidateCount, 0);
        }

        var documents = await due
            .OrderBy(document => document.Id)
            .Take(_complianceOptions.KycRetentionBatchSize)
            .ToListAsync(cancellationToken);
        var deletedAtUtc = timeProvider.GetUtcNow().UtcDateTime;
        var deletedCount = 0;
        foreach (var document in documents)
        {
            var tombstoneExists = await db.StorageDeletionTombstones.AnyAsync(
                row => row.Bucket == _storageOptions.DocsBucket && row.ObjectKey == document.FileKey,
                cancellationToken);
            if (!tombstoneExists)
            {
                db.StorageDeletionTombstones.Add(new StorageDeletionTombstone
                {
                    Bucket = _storageOptions.DocsBucket,
                    ObjectKey = document.FileKey,
                    Reason = "driver_document_retention",
                    CreatedAtUtc = deletedAtUtc,
                });
                await db.SaveChangesAsync(cancellationToken);
            }

            await storage.DeleteAllVersionsAsync(
                _storageOptions.DocsBucket,
                document.FileKey,
                cancellationToken);

            db.DriverDocuments.Remove(document);
            await db.SaveChangesAsync(cancellationToken);
            deletedCount++;
        }

        logger.LogInformation(
            "KYC document retention deleted {DeletedCount} of {CandidateCount} eligible documents",
            deletedCount,
            documents.Count);
        return new KycRetentionSweepResult(true, false, documents.Count, deletedCount);
    }
}
