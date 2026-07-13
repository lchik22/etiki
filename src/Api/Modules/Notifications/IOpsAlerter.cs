namespace Api.Modules.Notifications;

/// <summary>
/// Direct, immediate notification to the operations channel. Used where the
/// outbox cannot be the carrier — above all by the outbox processor itself
/// when a message keeps failing. Messages are plain text. Delivery failures
/// propagate so an outbox handler can retry them; callers that cannot retry
/// must catch and log the failure.
/// </summary>
public interface IOpsAlerter
{
    Task AlertAsync(string message, CancellationToken cancellationToken = default);
}

/// <summary>
/// Fallback used where no ops channel is configured: the alert is only as
/// loud as the application log.
/// </summary>
public sealed class LoggingOpsAlerter(ILogger<LoggingOpsAlerter> logger) : IOpsAlerter
{
    public Task AlertAsync(string message, CancellationToken cancellationToken = default)
    {
        logger.LogWarning("OPS ALERT (no ops channel configured): {Message}", message);
        return Task.CompletedTask;
    }
}
