namespace Api.Domain;

public enum PaymentStatus
{
    Created = 1,
    Pending = 2,
    Authorized = 3,
    Captured = 4,
    Failed = 5,
    Voided = 6,
}

/// <summary>
/// The platform's record of one online payment attempt for a booking. Provider
/// callbacks may only move the status forward through <see cref="TryAdvanceTo"/>;
/// repeated or stale results leave the row unchanged.
/// </summary>
public class Payment
{
    public long Id { get; set; }

    public long BookingId { get; set; }

    public Booking Booking { get; set; } = null!;

    public string Provider { get; set; } = null!;

    /// <summary>The provider order identifier used for status, capture, and reversal calls.</summary>
    public string? ProviderReference { get; set; }

    public int AmountTetri { get; set; }

    public PaymentStatus Status { get; set; } = PaymentStatus.Created;

    public DateTime? AuthorizedAtUtc { get; set; }

    public DateTime? CapturedAtUtc { get; set; }

    public DateTime CreatedAtUtc { get; set; } = DateTime.UtcNow;

    public DateTime UpdatedAtUtc { get; set; } = DateTime.UtcNow;

    /// <summary>
    /// Applies a provider-resolved state only when it is a legal advancement.
    /// Terminal, duplicate, and backward results are deliberately ignored.
    /// </summary>
    public bool TryAdvanceTo(PaymentStatus resolvedStatus, DateTime resolvedAtUtc)
    {
        if (resolvedAtUtc.Kind != DateTimeKind.Utc)
        {
            throw new ArgumentException("Payment resolution timestamps must be UTC.", nameof(resolvedAtUtc));
        }

        if (!PaymentTransitionMatrix.CanAdvance(Status, resolvedStatus))
        {
            return false;
        }

        Status = resolvedStatus;
        if (resolvedStatus is PaymentStatus.Authorized or PaymentStatus.Captured)
        {
            AuthorizedAtUtc ??= resolvedAtUtc;
        }

        if (resolvedStatus == PaymentStatus.Captured)
        {
            CapturedAtUtc ??= resolvedAtUtc;
        }

        UpdatedAtUtc = resolvedAtUtc;
        return true;
    }
}

public static class PaymentTransitionMatrix
{
    public static bool CanAdvance(PaymentStatus from, PaymentStatus to) => (from, to) switch
    {
        (PaymentStatus.Created, PaymentStatus.Pending or PaymentStatus.Authorized
            or PaymentStatus.Captured or PaymentStatus.Failed or PaymentStatus.Voided) => true,
        (PaymentStatus.Pending, PaymentStatus.Authorized or PaymentStatus.Captured
            or PaymentStatus.Failed or PaymentStatus.Voided) => true,
        (PaymentStatus.Authorized, PaymentStatus.Captured or PaymentStatus.Voided) => true,
        (PaymentStatus.Captured, PaymentStatus.Voided) => true,
        _ => false,
    };
}
