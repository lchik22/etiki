using System.Text.Json;
using Api.Domain;
using Api.Infrastructure;
using Api.Infrastructure.Outbox;
using Api.Modules.Booking;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace Api.Modules.Notifications;

public sealed class BookingEmailOutboxHandler(
    string type,
    AppDbContext db,
    IEmailSender emailSender,
    IBookingManageLinkService manageLinks,
    IOptions<ReceiptOptions> receiptOptions) : IOutboxMessageHandler
{
    public static readonly IReadOnlyList<string> MessageTypes =
    [
        OutboxMessageTypes.EmailBookingReceived,
        OutboxMessageTypes.EmailBookingConfirmed,
        OutboxMessageTypes.EmailBookingDeclined,
        OutboxMessageTypes.EmailBookingExpired,
        OutboxMessageTypes.EmailBookingCancelledByTraveler,
        OutboxMessageTypes.EmailBookingCancelledByDriver,
        OutboxMessageTypes.EmailDriverDetailsUpdated,
        OutboxMessageTypes.EmailTripReminder,
        OutboxMessageTypes.EmailPaymentReceipt,
    ];

    public string Type { get; } = type;

    public async Task HandleAsync(OutboxMessage message, CancellationToken cancellationToken)
    {
        var bookingId = ReadBookingId(message.PayloadJson);
        var booking = await db.Bookings
            .AsSplitQuery()
            .Include(row => row.RouteProduct)
            .Include(row => row.VehicleClass)
            .Include(row => row.AddOns).ThenInclude(item => item.AddOn)
            .Include(row => row.Driver).ThenInclude(driver => driver!.User)
            .Include(row => row.Driver).ThenInclude(driver => driver!.Vehicles)
            .Include(row => row.Payment)
            .SingleOrDefaultAsync(row => row.Id == bookingId, cancellationToken)
            ?? throw new InvalidOperationException($"Booking {bookingId} does not exist.");

        // A delayed message must not contradict a newer terminal state. The
        // original outbox row remains the event record, but delivery is inert.
        if (booking.PersonalDataErasedAtUtc is not null
            || !BookingEmails.IsRelevant(Type, booking))
        {
            return;
        }

        var deliveryKey = EmailDeliveryKey.For(message);
        var manageUrl = manageLinks.IssueViewUrl(booking.Id, booking.Locale);
        await emailSender.SendAsync(
            BookingEmails.Render(
                Type,
                booking,
                deliveryKey,
                manageUrl,
                receiptOptions.Value),
            cancellationToken);
    }

    private static long ReadBookingId(string payloadJson)
    {
        using var payload = JsonDocument.Parse(payloadJson);
        if (!payload.RootElement.TryGetProperty("bookingId", out var value)
            || !value.TryGetInt64(out var bookingId))
        {
            throw new InvalidOperationException("Booking email payload is missing bookingId.");
        }

        return bookingId;
    }
}
