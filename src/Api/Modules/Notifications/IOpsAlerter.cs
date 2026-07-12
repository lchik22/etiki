namespace Api.Modules.Notifications;

/// <summary>
/// Direct, immediate notification to the operations channel. Used where the
/// outbox cannot be the carrier — above all by the outbox processor itself
/// when a message keeps failing. Implementations must be safe to call from
/// background services and should not throw for delivery problems the caller
/// cannot act on.
/// </summary>
public interface IOpsAlerter
{
    Task AlertAsync(string message, CancellationToken cancellationToken = default);
}

/// <summary>
/// Fallback used until (or where) no ops channel is configured: the alert is
/// only as loud as the application log.
/// </summary>
public sealed class LoggingOpsAlerter(ILogger<LoggingOpsAlerter> logger) : IOpsAlerter
{
    public Task AlertAsync(string message, CancellationToken cancellationToken = default)
    {
        logger.LogWarning("OPS ALERT (no ops channel configured): {Message}", message);
        return Task.CompletedTask;
    }
}
