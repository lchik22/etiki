namespace Api.Domain;

/// <summary>
/// An exact provider callback retained for financial audit. The payment link is
/// nullable because malformed, forged, or unknown-order callbacks must still be
/// recorded before they can be resolved.
/// </summary>
public class PaymentEvent
{
    public long Id { get; set; }

    public long? PaymentId { get; set; }

    public Payment? Payment { get; set; }

    public string Provider { get; set; } = null!;

    public string? ProviderReference { get; set; }

    /// <summary>
    /// The callback body exactly as received. It is stored as text rather than a
    /// database JSON type so invalid JSON is retained instead of rejected.
    /// </summary>
    public string RawPayloadJson { get; set; } = null!;

    public PaymentStatus? ResolvedStatus { get; set; }

    public string? Note { get; set; }

    public DateTime ReceivedAtUtc { get; set; } = DateTime.UtcNow;
}
