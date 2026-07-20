using System.Text.Json;
using Api.Domain;
using Api.Infrastructure;
using Api.Infrastructure.Outbox;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace Api.Modules.Payments;

/// <summary>
/// Captures a confirmed booking's held funds. Repeating the same amount is the
/// provider-supported recovery path after a lost response.
/// </summary>
public sealed class PaymentCaptureOutboxHandler(
    AppDbContext db,
    IPaymentGateway gateway,
    TimeProvider timeProvider,
    IOptions<OutboxOptions> outboxOptions,
    IOutboxNudge outboxNudge) : IOutboxMessageHandler
{
    public string Type => OutboxMessageTypes.PaymentCapture;

    public async Task HandleAsync(OutboxMessage message, CancellationToken cancellationToken)
    {
        var bookingId = ReadPositiveId(message.PayloadJson, "bookingId");
        try
        {
            await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
            var payment = await db.Payments
                .FromSqlInterpolated($$"""
                    SELECT * FROM "Payments"
                    WHERE "BookingId" = {{bookingId}}
                    FOR UPDATE
                    """)
                .SingleOrDefaultAsync(cancellationToken)
                ?? throw new InvalidOperationException(
                    $"Online booking {bookingId} has no payment to capture.");

            if (payment.Status is PaymentStatus.Captured or PaymentStatus.Voided)
            {
                await transaction.CommitAsync(cancellationToken);
                return;
            }

            var bookingStatus = await db.Bookings
                .AsNoTracking()
                .Where(row => row.Id == bookingId)
                .Select(row => row.Status)
                .SingleAsync(cancellationToken);
            if (bookingStatus != BookingStatus.Confirmed)
            {
                await transaction.CommitAsync(cancellationToken);
                return;
            }
            if (payment.Provider != gateway.Provider
                || payment.Status != PaymentStatus.Authorized
                || string.IsNullOrWhiteSpace(payment.ProviderReference))
            {
                throw new PaymentGatewayException(
                    $"Payment {payment.Id} is not an authorized provider payment.");
            }

            var result = await gateway.CaptureAsync(
                new CapturePaymentGatewayRequest(
                    payment.ProviderReference,
                    payment.AmountTetri),
                cancellationToken);
            if (result.Status != PaymentStatus.Captured)
            {
                throw new PaymentGatewayException(
                    $"Payment capture returned unexpected status {result.Status}.");
            }

            if (!payment.TryAdvanceTo(
                PaymentStatus.Captured,
                timeProvider.GetUtcNow().UtcDateTime))
            {
                throw new InvalidOperationException(
                    $"Payment {payment.Id} did not advance after a successful capture.");
            }

            db.OutboxMessages.Add(OutboxMessage.Create(
                OutboxMessageTypes.EmailPaymentReceipt,
                new { bookingId }));
            await db.SaveChangesAsync(cancellationToken);

            await transaction.CommitAsync(cancellationToken);
            outboxNudge.Nudge();
        }
        catch (Exception exception) when (
            exception is not OperationCanceledException
            && message.Attempts >= outboxOptions.Value.MaxAttempts)
        {
            db.ChangeTracker.Clear();
            db.OutboxMessages.Add(OutboxMessage.Create(
                OutboxMessageTypes.PaymentInitiateRefund,
                new { captureMessageId = message.Id }));
            db.OutboxMessages.Add(OutboxMessage.Create(
                OutboxMessageTypes.OpsAlert,
                new
                {
                    kind = OpsAlertKinds.PaymentCaptureFailed,
                    bookingId,
                }));
            await db.SaveChangesAsync(cancellationToken);
            outboxNudge.Nudge();
            throw;
        }
    }

    internal static long ReadPositiveId(string payloadJson, string propertyName)
    {
        try
        {
            using var payload = JsonDocument.Parse(payloadJson);
            if (payload.RootElement.TryGetProperty(propertyName, out var value)
                && value.TryGetInt64(out var id)
                && id > 0)
            {
                return id;
            }
        }
        catch (JsonException)
        {
            // The stable error below is sufficient for outbox diagnostics.
        }

        throw new InvalidOperationException(
            $"Payment outbox payload is missing a valid {propertyName}.");
    }
}
