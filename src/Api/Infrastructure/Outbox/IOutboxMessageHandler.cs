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
