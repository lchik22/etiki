using Api.Domain;
using Api.Infrastructure;
using Api.Infrastructure.Outbox;

namespace Api.Modules.Payments;

/// <summary>
/// Durably accepts an exact provider callback before HTTP acknowledgement. The
/// outbox row is committed in the same transaction so a process restart cannot
/// strand an accepted financial event.
/// </summary>
public sealed class PaymentCallbackIngressService(
    AppDbContext db,
    IPaymentGateway gateway,
    IOutboxNudge outboxNudge,
    TimeProvider timeProvider)
{
    public async Task<long> AcceptAsync(
        string rawPayload,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(rawPayload);

        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
        var paymentEvent = new PaymentEvent
        {
            Provider = gateway.Provider,
            RawPayloadJson = rawPayload,
            ReceivedAtUtc = timeProvider.GetUtcNow().UtcDateTime,
        };
        db.PaymentEvents.Add(paymentEvent);
        await db.SaveChangesAsync(cancellationToken);

        db.OutboxMessages.Add(OutboxMessage.Create(
            OutboxMessageTypes.PaymentResolveCallback,
            new { paymentEventId = paymentEvent.Id }));
        await db.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);

        outboxNudge.Nudge();
        return paymentEvent.Id;
    }
}
