using System.Text.Json;
using Api.Domain;
using Api.Infrastructure;
using Api.Infrastructure.Outbox;
using Microsoft.EntityFrameworkCore;
using BookingEntity = Api.Domain.Booking;

namespace Api.Modules.Notifications;

/// <summary>
/// Renders durable booking alerts from current database values, keeping
/// contact details and rendered content out of the outbox payload.
/// </summary>
public sealed class TelegramOpsAlertHandler(
    AppDbContext db,
    IOpsAlerter opsAlerter) : IOutboxMessageHandler
{
    public string Type => OutboxMessageTypes.OpsAlert;

    public async Task HandleAsync(OutboxMessage message, CancellationToken cancellationToken)
    {
        var payload = ReadPayload(message.PayloadJson);
        var booking = await db.Bookings
            .Include(row => row.RouteProduct)
            .Include(row => row.Driver)
            .AsNoTracking()
            .SingleOrDefaultAsync(row => row.Id == payload.BookingId, cancellationToken)
            ?? throw new InvalidOperationException($"Booking {payload.BookingId} does not exist.");

        BookingDispatchOffer? offer = null;
        if (payload.OfferId is not null)
        {
            offer = await db.BookingDispatchOffers
                .Include(row => row.Driver)
                .AsNoTracking()
                .SingleOrDefaultAsync(
                    row => row.Id == payload.OfferId && row.BookingId == booking.Id,
                    cancellationToken)
                ?? throw new InvalidOperationException(
                    $"Dispatch offer {payload.OfferId} does not belong to booking {booking.Id}.");
        }

        await opsAlerter.AlertAsync(Render(payload.Kind, booking, offer), cancellationToken);
    }

    private static string Render(
        string kind,
        BookingEntity booking,
        BookingDispatchOffer? offer)
    {
        var eventText = kind switch
        {
            OpsAlertKinds.BookingConfirmationEscalated =>
                "Confirmation overdue: no driver has confirmed within the escalation window.",
            OpsAlertKinds.BookingCancelledByTraveler =>
                "Traveler cancelled the booking.",
            OpsAlertKinds.BookingCancelledByDriver =>
                $"Driver-side cancellation{DriverSuffix(booking.Driver)}. Arrange recovery and traveler follow-up.",
            OpsAlertKinds.BookingDeclined =>
                $"Direct dispatch declined{DriverSuffix(offer?.Driver)}. Arrange another driver or traveler follow-up.",
            OpsAlertKinds.BookingExpired when offer is null =>
                "Confirmation window expired without a driver confirmation. Arrange traveler follow-up.",
            OpsAlertKinds.BookingExpired =>
                $"All dispatch offers were declined; last response{DriverSuffix(offer.Driver)}. "
                + "Arrange traveler follow-up.",
            OpsAlertKinds.CrossDateOffersSuperseded =>
                $"Pending offer withdrawn{DriverSuffix(offer?.Driver)} after the driver confirmed another same-date trip.",
            OpsAlertKinds.DispatchOfferSendFailed =>
                $"Dispatch delivery failed repeatedly{DriverSuffix(offer?.Driver)}. Automatic retries continue; "
                + $"current offer status: {offer?.Status.ToString() ?? "unknown"}.",
            OpsAlertKinds.PaymentLateSuccess =>
                "Payment completed after the booking closed. A full automatic reversal was queued; verify its outcome.",
            OpsAlertKinds.PaymentCaptureFailed =>
                "Payment capture exhausted its retry limit. The held authorization was queued for reversal and needs manual review.",
            OpsAlertKinds.PaymentRefundFailed =>
                "The payment provider declined an automatic reversal. Manual money resolution is required.",
            OpsAlertKinds.PaymentDispatchUnavailable =>
                "Payment was authorized, but no eligible driver remained at dispatch. Arrange a driver before the confirmation window expires.",
            _ => throw new InvalidOperationException($"Unknown ops alert kind '{kind}'."),
        };

        return $"""
            🚨 {eventText}
            Booking: {booking.PublicCode}
            Route: {booking.RouteProduct.TitleEn}
            Pickup: {booking.TravelDate:yyyy-MM-dd} {booking.PickupTime:HH:mm} (Asia/Tbilisi)
            Current booking status: {booking.Status}
            """;
    }

    private static string DriverSuffix(Driver? driver) =>
        driver is null ? string.Empty : $" by {driver.DisplayName}";

    private static OpsAlertPayload ReadPayload(string payloadJson)
    {
        using var payload = JsonDocument.Parse(payloadJson);
        if (!payload.RootElement.TryGetProperty("kind", out var kindValue)
            || kindValue.ValueKind != JsonValueKind.String
            || string.IsNullOrWhiteSpace(kindValue.GetString())
            || !payload.RootElement.TryGetProperty("bookingId", out var bookingValue)
            || !bookingValue.TryGetInt64(out var bookingId))
        {
            throw new InvalidOperationException("Ops alert payload is missing kind or bookingId.");
        }

        long? offerId = null;
        if (payload.RootElement.TryGetProperty("offerId", out var offerValue))
        {
            if (!offerValue.TryGetInt64(out var parsedOfferId))
            {
                throw new InvalidOperationException("Ops alert payload has an invalid offerId.");
            }

            offerId = parsedOfferId;
        }

        return new OpsAlertPayload(kindValue.GetString()!, bookingId, offerId);
    }

    private sealed record OpsAlertPayload(string Kind, long BookingId, long? OfferId);
}
