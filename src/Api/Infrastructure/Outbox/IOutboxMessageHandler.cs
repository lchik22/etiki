using Api.Domain;

namespace Api.Infrastructure.Outbox;

/// <summary>
/// Delivers one outbox message type. Handlers execute under at-least-once
/// semantics — a crash after the external call but before the row is marked
/// processed means redelivery — so every handler must be idempotent at the
/// business level. Payloads carry identifiers only; handlers load fresh data
/// at delivery time.
/// </summary>
public interface IOutboxMessageHandler
{
    /// <summary>The message type this handler owns; exactly one handler per type.</summary>
    string Type { get; }

    Task HandleAsync(OutboxMessage message, CancellationToken cancellationToken);
}

/// <summary>
/// Signals that a failing handler already persisted a durable ops alert for
/// the failure. The processor keeps retrying the original message but avoids
/// sending a second, immediate alert for the same threshold crossing.
/// </summary>
public sealed class OutboxOpsAlertQueuedException(Exception innerException)
    : Exception(innerException.Message, innerException);
