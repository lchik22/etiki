using Api.Domain;
using Api.Modules.Notifications;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace Api.Infrastructure.Outbox;

/// <summary>
/// One delivery pass over the outbox. Due rows are claimed with
/// <c>FOR UPDATE SKIP LOCKED</c> so concurrent workers never contend or
/// double-claim; each message runs its handler in a fresh service scope so a
/// failing handler cannot poison the claim transaction. Outcomes — processed
/// marker, attempt count, backoff, last error — are committed together at the
/// end of the pass; a crash before that commit simply redelivers the batch,
/// which idempotent handlers absorb.
/// </summary>
public sealed class OutboxProcessor(
    AppDbContext db,
    IServiceScopeFactory scopeFactory,
    IOpsAlerter opsAlerter,
    IOptions<OutboxOptions> options,
    ILogger<OutboxProcessor> logger)
{
    /// <summary>Claims and handles one batch of due messages. Returns the number claimed.</summary>
    public async Task<int> ProcessDueAsync(CancellationToken cancellationToken)
    {
        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);

        var due = await db.OutboxMessages
            .FromSqlRaw("""
                SELECT * FROM "OutboxMessages"
                WHERE "ProcessedAtUtc" IS NULL
                  AND ("NextAttemptAtUtc" IS NULL OR "NextAttemptAtUtc" <= {0})
                ORDER BY "Id"
                LIMIT {1}
                FOR UPDATE SKIP LOCKED
                """, DateTime.UtcNow, options.Value.BatchSize)
            .ToListAsync(cancellationToken);

        foreach (var message in due)
        {
            cancellationToken.ThrowIfCancellationRequested();
            message.Attempts++;
            try
            {
                await HandleAsync(message, cancellationToken);
                message.ProcessedAtUtc = DateTime.UtcNow;
                message.NextAttemptAtUtc = null;
                message.LastError = null;
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                await RecordFailureAsync(message, ex, cancellationToken);
            }
        }

        await db.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        return due.Count;
    }

    private async Task HandleAsync(OutboxMessage message, CancellationToken cancellationToken)
    {
        await using var scope = scopeFactory.CreateAsyncScope();
        var handler = scope.ServiceProvider
            .GetServices<IOutboxMessageHandler>()
            .SingleOrDefault(h => h.Type == message.Type)
            ?? throw new InvalidOperationException(
                $"No handler registered for outbox message type '{message.Type}'.");
        await handler.HandleAsync(message, cancellationToken);
    }

    private async Task RecordFailureAsync(
        OutboxMessage message, Exception exception, CancellationToken cancellationToken)
    {
        var delaySeconds = Math.Min(
            options.Value.RetryMaxDelaySeconds,
            options.Value.RetryBaseDelaySeconds * Math.Pow(2, message.Attempts - 1));
        message.NextAttemptAtUtc = DateTime.UtcNow.AddSeconds(delaySeconds);
        message.LastError = Truncate(exception.ToString(), 4096);

        logger.LogError(
            exception,
            "Outbox message {MessageId} ({MessageType}) failed attempt {Attempts}; next attempt in {DelaySeconds}s",
            message.Id, message.Type, message.Attempts, delaySeconds);

        // A message failing this persistently needs a human; the alert fires
        // once at the threshold while retries continue underneath it.
        if (exception is not OutboxOpsAlertQueuedException
            && options.Value.AlertAfterAttempts > 0
            && message.Attempts == options.Value.AlertAfterAttempts)
        {
            try
            {
                await opsAlerter.AlertAsync(
                    $"Outbox message {message.Id} ({message.Type}) has failed "
                    + $"{message.Attempts} times. Last error: {Truncate(exception.Message, 500)}",
                    cancellationToken);
            }
            catch (Exception alertException) when (alertException is not OperationCanceledException)
            {
                logger.LogError(alertException,
                    "Failed to send ops alert for outbox message {MessageId}", message.Id);
            }
        }
    }

    private static string Truncate(string value, int maxLength) =>
        value.Length <= maxLength ? value : value[..maxLength];
}
