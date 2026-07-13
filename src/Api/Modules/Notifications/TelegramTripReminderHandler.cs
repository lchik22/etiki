using System.Net;
using System.Text.Json;
using Api.Domain;
using Api.Infrastructure;
using Api.Infrastructure.Outbox;
using Microsoft.EntityFrameworkCore;

namespace Api.Modules.Notifications;

public sealed class TelegramTripReminderHandler(
    AppDbContext db,
    ITelegramBotClient telegram) : IOutboxMessageHandler
{
    public string Type => OutboxMessageTypes.TelegramTripReminder;

    public async Task HandleAsync(OutboxMessage message, CancellationToken cancellationToken)
    {
        var bookingId = ReadBookingId(message.PayloadJson);
        var booking = await db.Bookings
            .Include(row => row.RouteProduct)
            .Include(row => row.Driver)
            .SingleOrDefaultAsync(row => row.Id == bookingId, cancellationToken)
            ?? throw new InvalidOperationException($"Booking {bookingId} does not exist.");

        if (booking.Status != BookingStatus.Confirmed)
        {
            return;
        }

        var chatId = booking.Driver?.TelegramChatId
            ?? throw new TelegramDeliveryException("Confirmed driver has not linked a Telegram chat.");
        var text = $"""
            ⏰ <b>მგზავრობის შეხსენება {Encode(booking.PublicCode)}</b>

            <b>მარშრუტი:</b> {Encode(booking.RouteProduct.TitleEn)}
            <b>თარიღი:</b> {booking.TravelDate:yyyy-MM-dd}
            <b>აყვანა:</b> {booking.PickupTime:HH:mm} — {Encode(booking.PickupText)}
            <b>მგზავრები:</b> {booking.Pax}
            """;

        await telegram.SendMessageAsync(new TelegramMessage(chatId, text, []), cancellationToken);
    }

    private static long ReadBookingId(string payloadJson)
    {
        using var payload = JsonDocument.Parse(payloadJson);
        if (!payload.RootElement.TryGetProperty("bookingId", out var value)
            || !value.TryGetInt64(out var bookingId))
        {
            throw new InvalidOperationException("Telegram trip reminder payload is missing bookingId.");
        }

        return bookingId;
    }

    private static string Encode(string value) => WebUtility.HtmlEncode(value);
}
