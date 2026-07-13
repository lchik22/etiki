using System.Text.Json;
using Api.Domain;
using Api.Infrastructure;
using Api.Infrastructure.Outbox;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace Api.Modules.Notifications;

public sealed class TelegramDispatchOfferHandler(
    AppDbContext db,
    ITelegramBotClient telegram,
    IOptions<OutboxOptions> outboxOptions) : IOutboxMessageHandler
{
    public string Type => OutboxMessageTypes.TelegramDispatchOffer;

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

        if (offer.TelegramMessageId is not null)
        {
            return;
        }

        if (offer.Status is not (DispatchOfferStatus.Pending or DispatchOfferStatus.SendFailed))
        {
            return;
        }

        try
        {
            var telegramMessageId = await telegram.SendMessageAsync(
                TelegramDispatchCardRenderer.Render(offer), cancellationToken);
            offer.TelegramMessageId = telegramMessageId;
            offer.SentAtUtc = DateTime.UtcNow;
            offer.Status = DispatchOfferStatus.Pending;
            await db.SaveChangesAsync(cancellationToken);
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            if (outboxOptions.Value.AlertAfterAttempts > 0
                && message.Attempts >= outboxOptions.Value.AlertAfterAttempts
                && offer.Status != DispatchOfferStatus.SendFailed)
            {
                offer.Status = DispatchOfferStatus.SendFailed;
                db.OutboxMessages.Add(OutboxMessage.Create(
                    OutboxMessageTypes.OpsAlert,
                    new
                    {
                        kind = OpsAlertKinds.DispatchOfferSendFailed,
                        bookingId = offer.BookingId,
                        offerId = offer.Id,
                    }));
                await db.SaveChangesAsync(cancellationToken);
                throw new OutboxOpsAlertQueuedException(exception);
            }

            throw;
        }
    }

    private static long ReadOfferId(string payloadJson)
    {
        using var payload = JsonDocument.Parse(payloadJson);
        if (!payload.RootElement.TryGetProperty("offerId", out var value)
            || !value.TryGetInt64(out var offerId))
        {
            throw new InvalidOperationException("Telegram dispatch payload is missing offerId.");
        }

        return offerId;
    }
}
