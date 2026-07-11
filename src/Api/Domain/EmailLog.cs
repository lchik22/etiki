namespace Api.Domain;

public enum EmailSendStatus
{
    Sent = 1,
    Failed = 2,
}

/// <summary>
/// Record of every outbound email attempt. The recipient address is personal data:
/// this table is in scope for the account-erasure workflow.
/// </summary>
public class EmailLog
{
    public long Id { get; set; }

    public string To { get; set; } = null!;

    /// <summary>Stable template identifier (e.g. "email-verification"), never rendered content.</summary>
    public string Template { get; set; } = null!;

    public long? BookingId { get; set; }

    public EmailSendStatus Status { get; set; }

    /// <summary>Provider-side message id, when the provider returns one.</summary>
    public string? ProviderRef { get; set; }

    public DateTime AtUtc { get; set; }
}
