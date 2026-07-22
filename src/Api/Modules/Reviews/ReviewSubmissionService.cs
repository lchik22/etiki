using Api.Domain;
using Api.Infrastructure;
using Microsoft.EntityFrameworkCore;

namespace Api.Modules.Reviews;

public enum ReviewSubmissionOutcome
{
    Submitted,
    InvalidOrExpiredToken,
    BookingIneligible,
    AlreadySubmitted,
}

public sealed record ReviewSubmissionResult(ReviewSubmissionOutcome Outcome, long? ReviewId = null);

public interface IReviewSubmissionService
{
    Task<ReviewSubmissionResult> SubmitAsync(
        SubmitReviewRequest request,
        CancellationToken cancellationToken = default);
}

public sealed class ReviewSubmissionService(
    AppDbContext db,
    IReviewLinkService links,
    TimeProvider timeProvider) : IReviewSubmissionService
{
    public async Task<ReviewSubmissionResult> SubmitAsync(
        SubmitReviewRequest request,
        CancellationToken cancellationToken = default)
    {
        if (!links.TryReadToken(request.Token, out var bookingId))
        {
            return new(ReviewSubmissionOutcome.InvalidOrExpiredToken);
        }

        var booking = await db.Bookings
            .AsNoTracking()
            .SingleOrDefaultAsync(row => row.Id == bookingId, cancellationToken);
        if (booking is null || booking.PersonalDataErasedAtUtc is not null)
        {
            return new(ReviewSubmissionOutcome.InvalidOrExpiredToken);
        }

        if (booking.Status != BookingStatus.Completed
            || booking.DriverId is null)
        {
            return new(ReviewSubmissionOutcome.BookingIneligible);
        }

        if (await db.Reviews.AnyAsync(
            review => review.BookingId == booking.Id,
            cancellationToken))
        {
            return new(ReviewSubmissionOutcome.AlreadySubmitted);
        }

        var now = timeProvider.GetUtcNow().UtcDateTime;
        var review = new Review
        {
            BookingId = booking.Id,
            DriverId = booking.DriverId.Value,
            RouteProductId = booking.RouteProductId,
            Rating = request.Rating,
            Text = request.Text.Trim(),
            Status = ReviewStatus.Pending,
            SubmittedAtUtc = now,
            TokenUsedAtUtc = now,
        };
        db.Reviews.Add(review);

        try
        {
            await db.SaveChangesAsync(cancellationToken);
            return new(ReviewSubmissionOutcome.Submitted, review.Id);
        }
        catch (DbUpdateException exception) when (exception.IsUniqueViolation())
        {
            return new(ReviewSubmissionOutcome.AlreadySubmitted);
        }
    }
}
