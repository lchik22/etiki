namespace Api.Infrastructure.Outbox;

public class OutboxOptions
{
    public const string SectionName = "Outbox";

    /// <summary>How long the processor sleeps between polls when not nudged.</summary>
    public int PollIntervalSeconds { get; set; } = 5;

    /// <summary>Maximum messages claimed per pass.</summary>
    public int BatchSize { get; set; } = 20;

    /// <summary>
    /// Failed-attempt count at which ops is alerted (once). Delivery keeps
    /// retrying afterwards, up to <see cref="MaxAttempts"/> — the alert asks a
    /// human to look while retries continue beneath it.
    /// </summary>
    public int AlertAfterAttempts { get; set; } = 5;

    /// <summary>
    /// Hard ceiling on delivery attempts. A message that fails this many times
    /// is abandoned: it schedules no further attempt, is never claimed again,
    /// and raises an ops alert. It stays in the table unprocessed so a human can
    /// inspect the failure and replay it deliberately.
    /// </summary>
    public int MaxAttempts { get; set; } = 20;

    /// <summary>First retry delay; each further failure doubles it.</summary>
    public int RetryBaseDelaySeconds { get; set; } = 15;

    /// <summary>
    /// Retry delay ceiling. Kept short relative to the booking confirmation
    /// window: an undelivered dispatch send is a booking at risk of expiring.
    /// </summary>
    public int RetryMaxDelaySeconds { get; set; } = 300;

    /// <summary>Processed messages older than this many days are purged.</summary>
    public int RetentionDays { get; set; } = 30;
}
