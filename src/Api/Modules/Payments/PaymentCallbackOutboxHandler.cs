using System.Text.Json;
using Api.Domain;
using Api.Infrastructure;
using Api.Infrastructure.Outbox;
using Microsoft.EntityFrameworkCore;

namespace Api.Modules.Payments;

/// <summary>
/// Resolves one durably accepted callback through the configured provider and
/// applies only an authenticated, reconciled, forward payment transition.
/// </summary>
public sealed class PaymentCallbackOutboxHandler(
    AppDbContext db,
    IPaymentGateway gateway,
    TimeProvider timeProvider) : IOutboxMessageHandler
{
    public string Type => OutboxMessageTypes.PaymentResolveCallback;

    public async Task HandleAsync(
        OutboxMessage message,
        CancellationToken cancellationToken)
    {
        var paymentEventId = ReadPaymentEventId(message.PayloadJson);
        var callback = await db.PaymentEvents
            .AsNoTracking()
            .SingleOrDefaultAsync(row => row.Id == paymentEventId, cancellationToken)
            ?? throw new InvalidOperationException($"Payment event {paymentEventId} does not exist.");

        if (callback.Note is not null)
        {
            return;
        }
        if (callback.Provider != gateway.Provider)
        {
            throw new InvalidOperationException(
                $"Payment event {paymentEventId} belongs to an unavailable provider.");
        }

        PaymentCallbackResolution resolution;
        try
        {
            resolution = await gateway.ResolveCallbackAsync(
                callback.RawPayloadJson,
                cancellationToken);
        }
        catch (PaymentCallbackAuthenticationException)
        {
            await RecordTerminalFailureAsync(
                paymentEventId,
                PaymentEventNotes.AuthenticationFailed,
                providerReference: null,
                cancellationToken: cancellationToken);
            return;
        }
        catch (PaymentGatewayOrderNotFoundException exception)
        {
            await RecordTerminalFailureAsync(
                paymentEventId,
                PaymentEventNotes.UnknownPayment,
                exception.ProviderReference,
                cancellationToken);
            return;
        }

        await ApplyResolutionAsync(paymentEventId, resolution, cancellationToken);
    }

    private async Task RecordTerminalFailureAsync(
        long paymentEventId,
        string note,
        string? providerReference,
        CancellationToken cancellationToken)
    {
        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
        var callback = await LockPaymentEventAsync(paymentEventId, cancellationToken);
        if (callback.Note is null)
        {
            callback.ProviderReference = providerReference;
            callback.Note = note;
            await db.SaveChangesAsync(cancellationToken);
        }

        await transaction.CommitAsync(cancellationToken);
    }

    private async Task ApplyResolutionAsync(
        long paymentEventId,
        PaymentCallbackResolution resolution,
        CancellationToken cancellationToken)
    {
        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
        var callback = await LockPaymentEventAsync(paymentEventId, cancellationToken);
        if (callback.Note is not null)
        {
            await transaction.CommitAsync(cancellationToken);
            return;
        }

        callback.ProviderReference = resolution.ProviderReference;
        callback.ResolvedStatus = resolution.Status;

        var payment = await db.Payments
            .FromSqlInterpolated($$"""
                SELECT * FROM "Payments"
                WHERE "Provider" = {{gateway.Provider}}
                  AND "ProviderReference" = {{resolution.ProviderReference}}
                FOR UPDATE
                """)
            .SingleOrDefaultAsync(cancellationToken);
        if (payment is null)
        {
            callback.Note = PaymentEventNotes.UnknownPayment;
            await db.SaveChangesAsync(cancellationToken);
            await transaction.CommitAsync(cancellationToken);
            return;
        }

        callback.PaymentId = payment.Id;
        if (resolution.AmountTetri != payment.AmountTetri || resolution.Currency != "GEL")
        {
            callback.Note = PaymentEventNotes.ReconciliationMismatch;
            await db.SaveChangesAsync(cancellationToken);
            await transaction.CommitAsync(cancellationToken);
            return;
        }

        callback.Note = payment.TryAdvanceTo(
            resolution.Status,
            timeProvider.GetUtcNow().UtcDateTime)
            ? PaymentEventNotes.Advanced
            : PaymentEventNotes.IgnoredNonAdvancing;
        await db.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
    }

    private Task<PaymentEvent> LockPaymentEventAsync(
        long paymentEventId,
        CancellationToken cancellationToken) =>
        db.PaymentEvents
            .FromSqlInterpolated($$"""
                SELECT * FROM "PaymentEvents"
                WHERE "Id" = {{paymentEventId}}
                FOR UPDATE
                """)
            .SingleAsync(cancellationToken);

    private static long ReadPaymentEventId(string payloadJson)
    {
        try
        {
            using var payload = JsonDocument.Parse(payloadJson);
            if (payload.RootElement.TryGetProperty("paymentEventId", out var value)
                && value.TryGetInt64(out var paymentEventId)
                && paymentEventId > 0)
            {
                return paymentEventId;
            }
        }
        catch (JsonException)
        {
            // The stable error below keeps provider payloads and parser details
            // out of outbox diagnostics.
        }

        throw new InvalidOperationException(
            "Payment callback outbox payload is missing a valid paymentEventId.");
    }
}
