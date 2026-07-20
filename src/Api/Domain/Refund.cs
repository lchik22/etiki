namespace Api.Domain;

public enum RefundStatus
{
    Initiated = 1,
    Succeeded = 2,
    Failed = 3,
}

/// <summary>
/// A payment-backed reversal. Refund progress lives here rather than being
/// encoded in <see cref="Payment.Status"/>, allowing multiple partial reversals
/// while the original payment remains captured.
/// </summary>
public class Refund
{
    public const string TotalWithinPaymentConstraintName = "CK_Refunds_TotalWithinPayment";
    public const string OneInitiatedPerPaymentIndexName = "IX_Refunds_OneInitiatedPerPayment";

    public long Id { get; set; }

    public long PaymentId { get; set; }

    public Payment Payment { get; set; } = null!;

    /// <summary>
    /// Stable business cause for this refund. It lets an outbox redelivery find
    /// the row created before the first provider call and reuse that row id as
    /// the provider idempotency reference.
    /// </summary>
    public string SourceKey { get; set; } = null!;

    public int AmountTetri { get; set; }

    public string Reason { get; set; } = null!;

    public RefundStatus Status { get; set; } = RefundStatus.Initiated;

    public string? ProviderReference { get; set; }

    public DateTime CreatedAtUtc { get; set; } = DateTime.UtcNow;

    public DateTime UpdatedAtUtc { get; set; } = DateTime.UtcNow;
}
