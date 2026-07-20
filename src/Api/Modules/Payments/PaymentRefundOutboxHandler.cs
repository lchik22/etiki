using System.Text.Json;
using Api.Domain;
using Api.Infrastructure;
using Api.Infrastructure.Outbox;
using Microsoft.EntityFrameworkCore;

namespace Api.Modules.Payments;

/// <summary>
/// Materializes the refund before contacting the provider, then uses that row
/// id for every provider retry. The source key makes outbox redelivery converge
/// on the same row even if the previous process stopped after the API call.
/// </summary>
public sealed class PaymentRefundOutboxHandler(
    AppDbContext db,
    IPaymentGateway gateway,
    TimeProvider timeProvider,
    IOutboxNudge outboxNudge) : IOutboxMessageHandler
{
    public string Type => OutboxMessageTypes.PaymentInitiateRefund;

    public async Task HandleAsync(OutboxMessage message, CancellationToken cancellationToken)
    {
        var request = await ResolveRequestAsync(message.PayloadJson, cancellationToken);
        var refund = await FindOrCreateRefundAsync(request, cancellationToken);
        if (refund.Status is RefundStatus.Succeeded or RefundStatus.Failed)
        {
            return;
        }

        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
        var payment = await db.Payments
            .FromSqlInterpolated($$"""
                SELECT * FROM "Payments"
                WHERE "Id" = {{request.PaymentId}}
                FOR UPDATE
                """)
            .SingleAsync(cancellationToken);
        var lockedRefund = await db.Refunds
            .FromSqlInterpolated($$"""
                SELECT * FROM "Refunds"
                WHERE "Id" = {{refund.Id}}
                FOR UPDATE
                """)
            .SingleAsync(cancellationToken);
        if (lockedRefund.Status is RefundStatus.Succeeded or RefundStatus.Failed)
        {
            await transaction.CommitAsync(cancellationToken);
            return;
        }
        if (payment.Status == PaymentStatus.Authorized
            && lockedRefund.AmountTetri != payment.AmountTetri)
        {
            throw new PaymentGatewayException(
                "A partial refund must wait until the authorization is captured.");
        }
        if (payment.Provider != gateway.Provider
            || payment.Status is not PaymentStatus.Authorized and not PaymentStatus.Captured
            || string.IsNullOrWhiteSpace(payment.ProviderReference))
        {
            throw new PaymentGatewayException(
                $"Payment {payment.Id} cannot be reversed from status {payment.Status}.");
        }

        var result = await gateway.RefundAsync(
            new RefundPaymentGatewayRequest(
                lockedRefund.Id,
                payment.ProviderReference,
                lockedRefund.AmountTetri,
                payment.AmountTetri,
                payment.Status),
            cancellationToken);

        lockedRefund.Status = result.Status;
        lockedRefund.ProviderReference = result.ProviderReference;
        lockedRefund.UpdatedAtUtc = timeProvider.GetUtcNow().UtcDateTime;

        if (result.Status == RefundStatus.Succeeded
            && lockedRefund.AmountTetri == payment.AmountTetri)
        {
            payment.TryAdvanceTo(PaymentStatus.Voided, timeProvider.GetUtcNow().UtcDateTime);
        }
        else if (result.Status == RefundStatus.Failed)
        {
            db.OutboxMessages.Add(OutboxMessage.Create(
                OutboxMessageTypes.OpsAlert,
                new
                {
                    kind = OpsAlertKinds.PaymentRefundFailed,
                    bookingId = request.BookingId,
                }));
        }

        await db.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        outboxNudge.Nudge();

        if (result.Status == RefundStatus.Initiated)
        {
            throw new PaymentGatewayException(
                "Payment reversal is still processing and will be checked again.");
        }
    }

    private async Task<Refund> FindOrCreateRefundAsync(
        RefundRequest request,
        CancellationToken cancellationToken)
    {
        var existing = await db.Refunds
            .AsNoTracking()
            .SingleOrDefaultAsync(row => row.SourceKey == request.SourceKey, cancellationToken);
        if (existing is not null)
        {
            return existing;
        }

        var refund = new Refund
        {
            PaymentId = request.PaymentId,
            SourceKey = request.SourceKey,
            AmountTetri = request.AmountTetri,
            Reason = request.Reason,
            Status = RefundStatus.Initiated,
            CreatedAtUtc = timeProvider.GetUtcNow().UtcDateTime,
            UpdatedAtUtc = timeProvider.GetUtcNow().UtcDateTime,
        };
        db.Refunds.Add(refund);
        await db.SaveChangesAsync(cancellationToken);
        db.Entry(refund).State = EntityState.Detached;
        return refund;
    }

    private async Task<RefundRequest> ResolveRequestAsync(
        string payloadJson,
        CancellationToken cancellationToken)
    {
        using var payload = ParsePayload(payloadJson);
        var root = payload.RootElement;
        var bookingId = OptionalPositiveId(root, "bookingId");
        var paymentEventId = OptionalPositiveId(root, "paymentEventId");
        var captureMessageId = OptionalPositiveId(root, "captureMessageId");
        if ((bookingId is not null ? 1 : 0)
            + (paymentEventId is not null ? 1 : 0)
            + (captureMessageId is not null ? 1 : 0) != 1)
        {
            throw new InvalidOperationException(
                "Refund outbox payload must contain exactly one source identifier.");
        }

        if (bookingId is not null)
        {
            return await ResolveBookingRefundAsync(bookingId.Value, cancellationToken);
        }
        if (paymentEventId is not null)
        {
            var paymentEvent = await db.PaymentEvents
                .AsNoTracking()
                .SingleOrDefaultAsync(row => row.Id == paymentEventId.Value, cancellationToken)
                ?? throw new InvalidOperationException(
                    $"Payment event {paymentEventId.Value} does not exist.");
            if (paymentEvent.PaymentId is null)
            {
                throw new InvalidOperationException(
                    $"Payment event {paymentEvent.Id} is not linked to a payment.");
            }

            var payment = await LoadPaymentAsync(paymentEvent.PaymentId.Value, cancellationToken);
            return new RefundRequest(
                payment.BookingId,
                payment.Id,
                $"payment-event:{paymentEvent.Id}",
                payment.AmountTetri,
                "Payment completed after booking closed");
        }

        var requiredCaptureMessageId = captureMessageId
            ?? throw new InvalidOperationException("Refund capture source is missing.");
        var captureMessage = await db.OutboxMessages
            .AsNoTracking()
            .SingleOrDefaultAsync(row => row.Id == requiredCaptureMessageId, cancellationToken)
            ?? throw new InvalidOperationException(
                $"Capture message {requiredCaptureMessageId} does not exist.");
        if (captureMessage.Type != OutboxMessageTypes.PaymentCapture)
        {
            throw new InvalidOperationException(
                $"Outbox message {captureMessage.Id} is not a capture request.");
        }

        var capturedBookingId = PaymentCaptureOutboxHandler.ReadPositiveId(
            captureMessage.PayloadJson,
            "bookingId");
        var capturedPayment = await LoadPaymentByBookingAsync(capturedBookingId, cancellationToken);
        return new RefundRequest(
            capturedBookingId,
            capturedPayment.Id,
            $"capture-message:{captureMessage.Id}",
            capturedPayment.AmountTetri,
            "Capture failed after retries");
    }

    private async Task<RefundRequest> ResolveBookingRefundAsync(
        long bookingId,
        CancellationToken cancellationToken)
    {
        var booking = await db.Bookings
            .AsNoTracking()
            .SingleOrDefaultAsync(row => row.Id == bookingId, cancellationToken)
            ?? throw new InvalidOperationException($"Booking {bookingId} does not exist.");
        var payment = await LoadPaymentByBookingAsync(bookingId, cancellationToken);

        var (amount, reason) = booking.Status switch
        {
            BookingStatus.Declined => (payment.AmountTetri, "Driver declined"),
            BookingStatus.Expired => (payment.AmountTetri, "Confirmation expired"),
            BookingStatus.CancelledByDriver => (payment.AmountTetri, "Driver cancellation"),
            BookingStatus.CancelledByTraveler => (
                await TravelerRefundAmountAsync(bookingId, cancellationToken),
                "Traveler cancellation"),
            _ => throw new InvalidOperationException(
                $"Booking {bookingId} is not in a refundable terminal state."),
        };
        if (amount <= 0)
        {
            throw new InvalidOperationException($"Booking {bookingId} has no refund amount.");
        }

        return new RefundRequest(
            bookingId,
            payment.Id,
            $"booking:{bookingId}",
            amount,
            reason);
    }

    private async Task<int> TravelerRefundAmountAsync(
        long bookingId,
        CancellationToken cancellationToken) =>
        await db.BookingStateTransitions
            .AsNoTracking()
            .Where(row => row.BookingId == bookingId
                && row.ToStatus == BookingStatus.CancelledByTraveler)
            .OrderByDescending(row => row.Id)
            .Select(row => row.RefundTetri)
            .FirstAsync(cancellationToken)
        ?? throw new InvalidOperationException(
            $"Traveler cancellation for booking {bookingId} has no refund amount.");

    private async Task<Payment> LoadPaymentByBookingAsync(
        long bookingId,
        CancellationToken cancellationToken) =>
        await db.Payments
            .AsNoTracking()
            .SingleOrDefaultAsync(row => row.BookingId == bookingId, cancellationToken)
        ?? throw new InvalidOperationException(
            $"Online booking {bookingId} has no payment.");

    private async Task<Payment> LoadPaymentAsync(long paymentId, CancellationToken cancellationToken) =>
        await db.Payments
            .AsNoTracking()
            .SingleOrDefaultAsync(row => row.Id == paymentId, cancellationToken)
        ?? throw new InvalidOperationException($"Payment {paymentId} does not exist.");

    private static JsonDocument ParsePayload(string payloadJson)
    {
        try
        {
            return JsonDocument.Parse(payloadJson);
        }
        catch (JsonException exception)
        {
            throw new InvalidOperationException("Refund outbox payload is invalid JSON.", exception);
        }
    }

    private static long? OptionalPositiveId(JsonElement payload, string propertyName)
    {
        if (!payload.TryGetProperty(propertyName, out var value))
        {
            return null;
        }
        if (!value.TryGetInt64(out var id) || id <= 0)
        {
            throw new InvalidOperationException(
                $"Refund outbox payload contains an invalid {propertyName}.");
        }

        return id;
    }

    private sealed record RefundRequest(
        long BookingId,
        long PaymentId,
        string SourceKey,
        int AmountTetri,
        string Reason);
}
