using Api.Domain;
using Api.Infrastructure;
using Api.Infrastructure.Auditing;
using Api.Infrastructure.RateLimiting;
using Api.Modules.Identity;
using Microsoft.EntityFrameworkCore;

namespace Api.Modules.Reviews;

public sealed record AdminReviewResponse(
    long Id,
    string BookingCode,
    string DriverName,
    string RouteTitle,
    int Rating,
    string Text,
    string Status,
    string? RejectionReason,
    DateTime SubmittedAtUtc,
    DateTime? ModeratedAtUtc);

public static class ReviewEndpoints
{
    public static IEndpointRouteBuilder MapReviewEndpoints(this IEndpointRouteBuilder app)
    {
        app.MapPost("/api/v1/reviews", SubmitReview)
            .WithValidation<SubmitReviewRequest>()
            .RequireRateLimiting(RateLimitPolicies.PublicForm);

        var admin = app.MapGroup("/api/v1/admin/reviews")
            .RequireAuthorization(AuthPolicies.Admin);
        admin.MapGet("", ListReviews);
        admin.MapPost("/{id:long}/approve", ApproveReview);
        admin.MapPost("/{id:long}/reject", RejectReview)
            .WithValidation<RejectReviewRequest>();

        return app;
    }

    private static async Task<IResult> SubmitReview(
        SubmitReviewRequest request,
        IReviewSubmissionService service,
        CancellationToken cancellationToken)
    {
        var result = await service.SubmitAsync(request, cancellationToken);
        return result.Outcome switch
        {
            ReviewSubmissionOutcome.Submitted => TypedResults.Accepted((string?)null),
            ReviewSubmissionOutcome.InvalidOrExpiredToken => TypedResults.Problem(
                title: "Review link is invalid or expired.",
                detail: "Review links expire 30 days after they are issued.",
                statusCode: StatusCodes.Status400BadRequest),
            ReviewSubmissionOutcome.BookingIneligible => TypedResults.Problem(
                title: "Review is unavailable.",
                detail: "Only completed trips with an assigned driver can be reviewed.",
                statusCode: StatusCodes.Status409Conflict),
            ReviewSubmissionOutcome.AlreadySubmitted => TypedResults.Problem(
                title: "Review already submitted.",
                detail: "Each booking can be reviewed once.",
                statusCode: StatusCodes.Status409Conflict),
            _ => throw new ArgumentOutOfRangeException(),
        };
    }

    private static async Task<IResult> ListReviews(
        string? status,
        AppDbContext db,
        CancellationToken cancellationToken)
    {
        if (!TryParseStatus(status, out var parsedStatus, out var includeAll))
        {
            return TypedResults.Problem(
                title: "Unknown review status.",
                detail: "Use pending, approved, rejected, or all.",
                statusCode: StatusCodes.Status400BadRequest);
        }

        var query = db.Reviews.AsNoTracking();
        if (!includeAll)
        {
            query = query.Where(row => row.Status == parsedStatus);
        }

        var reviews = await query
            .OrderBy(row => row.SubmittedAtUtc)
            .ThenBy(row => row.Id)
            .Select(row => new AdminReviewResponse(
                row.Id,
                row.Booking.PublicCode,
                row.Driver.DisplayName,
                row.RouteProduct.TitleEn,
                row.Rating,
                row.Text,
                StatusValue(row.Status),
                row.RejectionReason,
                row.SubmittedAtUtc,
                row.ModeratedAtUtc))
            .ToListAsync(cancellationToken);

        return TypedResults.Ok(reviews);
    }

    private static Task<IResult> ApproveReview(
        long id,
        ICurrentActor actor,
        IReviewModerationService service,
        CancellationToken cancellationToken) =>
        ModerateAsync(
            service.ApproveAsync(id, RequireActor(actor), cancellationToken));

    private static Task<IResult> RejectReview(
        long id,
        RejectReviewRequest request,
        ICurrentActor actor,
        IReviewModerationService service,
        CancellationToken cancellationToken) =>
        ModerateAsync(
            service.RejectAsync(id, RequireActor(actor), request.Reason, cancellationToken));

    private static async Task<IResult> ModerateAsync(Task<ReviewModerationOutcome> action)
    {
        var outcome = await action;
        return outcome switch
        {
            ReviewModerationOutcome.Moderated => TypedResults.NoContent(),
            ReviewModerationOutcome.NotFound => TypedResults.Problem(
                title: "Review not found.",
                statusCode: StatusCodes.Status404NotFound),
            ReviewModerationOutcome.AlreadyModerated => TypedResults.Problem(
                title: "Review has already been moderated.",
                detail: "Approved and rejected reviews cannot return to the moderation queue.",
                statusCode: StatusCodes.Status409Conflict),
            _ => throw new ArgumentOutOfRangeException(),
        };
    }

    private static long RequireActor(ICurrentActor actor) => actor.UserId
        ?? throw new InvalidOperationException("An authenticated admin user id is required.");

    private static bool TryParseStatus(
        string? value,
        out ReviewStatus status,
        out bool includeAll)
    {
        includeAll = false;
        switch (value ?? "pending")
        {
            case "pending":
                status = ReviewStatus.Pending;
                return true;
            case "approved":
                status = ReviewStatus.Approved;
                return true;
            case "rejected":
                status = ReviewStatus.Rejected;
                return true;
            case "all":
                status = default;
                includeAll = true;
                return true;
            default:
                status = default;
                return false;
        }
    }

    private static string StatusValue(ReviewStatus status) => status switch
    {
        ReviewStatus.Pending => "pending",
        ReviewStatus.Approved => "approved",
        ReviewStatus.Rejected => "rejected",
        _ => throw new ArgumentOutOfRangeException(nameof(status), status, null),
    };
}
