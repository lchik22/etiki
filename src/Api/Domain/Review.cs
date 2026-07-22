namespace Api.Domain;

public enum ReviewStatus
{
    Pending = 1,
    Approved = 2,
    Rejected = 3,
}

/// <summary>
/// A verified review of one completed booking. The booking relationship is
/// unique, so the emailed credential can create at most one review even when
/// two submissions race.
/// </summary>
public class Review
{
    public const string OnePerBookingIndexName = "IX_Reviews_BookingId";
    public const string ValidRatingConstraintName = "CK_Reviews_RatingRange";
    public const string ValidModerationConstraintName = "CK_Reviews_ModerationState";

    public long Id { get; set; }

    public long BookingId { get; set; }

    public Booking Booking { get; set; } = null!;

    public long DriverId { get; set; }

    public Driver Driver { get; set; } = null!;

    public long RouteProductId { get; set; }

    public RouteProduct RouteProduct { get; set; } = null!;

    public int Rating { get; set; }

    public string Text { get; set; } = null!;

    public ReviewStatus Status { get; set; } = ReviewStatus.Pending;

    public string? RejectionReason { get; set; }

    public DateTime SubmittedAtUtc { get; set; } = DateTime.UtcNow;

    /// <summary>The instant the review-submit bearer credential was consumed.</summary>
    public DateTime TokenUsedAtUtc { get; set; }

    public DateTime? ModeratedAtUtc { get; set; }

    public long? ModeratedByUserId { get; set; }

    public AppUser? ModeratedByUser { get; set; }
}
