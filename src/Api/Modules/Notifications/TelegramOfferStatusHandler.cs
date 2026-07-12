using System.Text.Json;
using Api.Domain;
using Api.Infrastructure;
using Api.Infrastructure.Outbox;
using Microsoft.EntityFrameworkCore;

namespace Api.Modules.Notifications;

public sealed class TelegramOfferStatusHandler(
    AppDbContext db,
    ITelegramBotClient telegram) : IOutboxMessageHandler
{
    public string Type => OutboxMessageTypes.TelegramOfferStatusChanged;

    public async Task HandleAsync(OutboxMessage message, CancellationToken cancellationToken)
    {
        var offerId = ReadOfferId(message.PayloadJson);
        var offer = await db.BookingDispatchOffers
            .Include(row => row.Driver)
            .Include(row => row.Booking).ThenInclude(booking => booking.RouteProduct)
            .Include(row => row.Booking).ThenInclude(booking => booking.VehicleClass)
            .Include(row => row.Booking).ThenInclude(booking => booking.AddOns).ThenInclude(item => item.AddOn)
            .AsSplitQuery()
            .SingleOrDefaultAsync(row => row.Id == offerId, cancellationToken)
            ?? throw new InvalidOperationException($"Dispatch offer {offerId} does not exist.");

        if (offer.TelegramMessageId is null || offer.Driver.TelegramChatId is null)
        {
            return;
        }

        var card = TelegramDispatchCardRenderer.RenderCurrentStatus(offer);
        await telegram.EditMessageAsync(
            card.ChatId,
            offer.TelegramMessageId.Value,
            card.Text,
            cancellationToken);
    }

    private static long ReadOfferId(string payloadJson)
    {
        using var payload = JsonDocument.Parse(payloadJson);
        if (!payload.RootElement.TryGetProperty("offerId", out var value)
            || !value.TryGetInt64(out var offerId))
        {
            throw new InvalidOperationException("Telegram offer-status payload is missing offerId.");
        }

        return offerId;
    }
}
