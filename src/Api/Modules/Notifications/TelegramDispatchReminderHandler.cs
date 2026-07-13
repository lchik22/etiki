using System.Text.Json;
using Api.Domain;
using Api.Infrastructure;
using Api.Infrastructure.Outbox;
using Microsoft.EntityFrameworkCore;

namespace Api.Modules.Notifications;

public sealed class TelegramDispatchReminderHandler(
    AppDbContext db,
    ITelegramBotClient telegram) : IOutboxMessageHandler
{
    public string Type => OutboxMessageTypes.TelegramDispatchReminder;

    public async Task HandleAsync(OutboxMessage message, CancellationToken cancellationToken)
    {
        var offerId = ReadId(message.PayloadJson, "offerId");
        var offer = await db.BookingDispatchOffers
            .Include(row => row.Driver)
            .Include(row => row.Booking).ThenInclude(booking => booking.RouteProduct)
            .Include(row => row.Booking).ThenInclude(booking => booking.VehicleClass)
            .Include(row => row.Booking).ThenInclude(booking => booking.AddOns).ThenInclude(item => item.AddOn)
            .AsSplitQuery()
            .SingleOrDefaultAsync(row => row.Id == offerId, cancellationToken)
            ?? throw new InvalidOperationException($"Dispatch offer {offerId} does not exist.");

        // A queued reminder can lose its race with a driver response. Fresh
        // state wins, so a closed offer is never presented as actionable.
        if (offer.Status != DispatchOfferStatus.Pending || offer.TelegramMessageId is null)
        {
            return;
        }

        await telegram.SendMessageAsync(
            TelegramDispatchCardRenderer.RenderReminder(offer), cancellationToken);
    }

    private static long ReadId(string payloadJson, string propertyName)
    {
        using var payload = JsonDocument.Parse(payloadJson);
        if (!payload.RootElement.TryGetProperty(propertyName, out var value)
            || !value.TryGetInt64(out var id))
        {
            throw new InvalidOperationException($"Telegram reminder payload is missing {propertyName}.");
        }

        return id;
    }
}
