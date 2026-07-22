using Api.Domain;
using Api.Infrastructure;
using Microsoft.EntityFrameworkCore;

namespace Api.Modules.Reviews;

public enum ReviewModerationOutcome
{
    Moderated,
    NotFound,
    AlreadyModerated,
}

public interface IReviewModerationService
{
    Task<ReviewModerationOutcome> ApproveAsync(
        long reviewId,
        long adminUserId,
        CancellationToken cancellationToken = default);

    Task<ReviewModerationOutcome> RejectAsync(
        long reviewId,
        long adminUserId,
        string reason,
        CancellationToken cancellationToken = default);
}

public sealed class ReviewModerationService(
    AppDbContext db,
    TimeProvider timeProvider) : IReviewModerationService
{
    public Task<ReviewModerationOutcome> ApproveAsync(
        long reviewId,
        long adminUserId,
        CancellationToken cancellationToken = default) =>
        ModerateAsync(reviewId, adminUserId, ReviewStatus.Approved, null, cancellationToken);

    public Task<ReviewModerationOutcome> RejectAsync(
        long reviewId,
        long adminUserId,
        string reason,
        CancellationToken cancellationToken = default) =>
        ModerateAsync(
            reviewId,
            adminUserId,
            ReviewStatus.Rejected,
            reason.Trim(),
            cancellationToken);

    private async Task<ReviewModerationOutcome> ModerateAsync(
        long reviewId,
        long adminUserId,
        ReviewStatus status,
        string? rejectionReason,
        CancellationToken cancellationToken)
    {
        var review = await db.Reviews.SingleOrDefaultAsync(
            row => row.Id == reviewId,
            cancellationToken);
        if (review is null)
        {
            return ReviewModerationOutcome.NotFound;
        }

        if (review.Status != ReviewStatus.Pending)
        {
            return ReviewModerationOutcome.AlreadyModerated;
        }

        review.Status = status;
        review.RejectionReason = rejectionReason;
        review.ModeratedAtUtc = timeProvider.GetUtcNow().UtcDateTime;
        review.ModeratedByUserId = adminUserId;

        try
        {
            await db.SaveChangesAsync(cancellationToken);
            return ReviewModerationOutcome.Moderated;
        }
        catch (DbUpdateConcurrencyException)
        {
            return ReviewModerationOutcome.AlreadyModerated;
        }
    }
}
