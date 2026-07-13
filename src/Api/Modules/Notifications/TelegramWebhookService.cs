using Api.Infrastructure;
using Api.Modules.Booking;
using Microsoft.EntityFrameworkCore;

namespace Api.Modules.Notifications;

public sealed class TelegramWebhookService(
    AppDbContext db,
    ITelegramLinkService links,
    IBookingStateMachine bookingStateMachine,
    ITelegramBotClient telegram,
    ILogger<TelegramWebhookService> logger)
{
    public async Task HandleAsync(TelegramUpdate update, CancellationToken cancellationToken)
    {
        if (update.Message is { } message)
        {
            await HandleMessageAsync(message, cancellationToken);
            return;
        }

        if (update.CallbackQuery is { } callback)
        {
            await HandleCallbackAsync(callback, cancellationToken);
        }
    }

    private async Task HandleMessageAsync(
        TelegramIncomingMessage message,
        CancellationToken cancellationToken)
    {
        if (message.Chat.Type != "private"
            || message.From?.Id != message.Chat.Id
            || !TryReadStartParameter(message.Text, out var parameter))
        {
            return;
        }

        var outcome = await links.RedeemAsync(parameter, message.Chat.Id, cancellationToken);
        var answer = outcome switch
        {
            TelegramLinkRedeemOutcome.Linked => "✅ Telegram ანგარიში დაკავშირებულია.",
            TelegramLinkRedeemOutcome.Expired => "⌛ ბმულს ვადა გაუვიდა. შექმენით ახალი ბმული კონსოლიდან.",
            TelegramLinkRedeemOutcome.ChatAlreadyLinked => "⚠️ ეს Telegram ანგარიში უკვე დაკავშირებულია.",
            _ => "⚠️ ბმული არასწორია ან უკვე გამოყენებულია.",
        };

        try
        {
            await telegram.SendMessageAsync(
                new TelegramMessage(message.Chat.Id, answer, []), cancellationToken);
        }
        catch (TelegramDeliveryException exception)
        {
            // The link transaction is authoritative. A missing acknowledgement
            // must not make Telegram replay a now-consumed one-time code.
            logger.LogWarning(exception, "Telegram link acknowledgement could not be delivered");
        }
    }

    private async Task HandleCallbackAsync(
        TelegramCallbackQuery callback,
        CancellationToken cancellationToken)
    {
        if (!TryReadOfferAction(callback.Data, out var offerId, out var action)
            || callback.Message is null)
        {
            await TryAnswerCallbackAsync(
                callback.Id, "მოქმედება მიუწვდომელია.", cancellationToken);
            return;
        }

        var authorization = await db.BookingDispatchOffers
            .Where(offer => offer.Id == offerId)
            .Select(offer => new { offer.Driver.TelegramChatId })
            .SingleOrDefaultAsync(cancellationToken);
        if (authorization?.TelegramChatId is null
            || authorization.TelegramChatId != callback.From.Id
            || authorization.TelegramChatId != callback.Message.Chat.Id
            || callback.Message.Chat.Type != "private")
        {
            await TryAnswerCallbackAsync(
                callback.Id, "მოქმედება მიუწვდომელია.", cancellationToken);
            return;
        }

        var result = action == "confirm"
            ? await bookingStateMachine.ConfirmOfferAsync(offerId, cancellationToken)
            : await bookingStateMachine.DeclineOfferAsync(offerId, reason: null, ct: cancellationToken);
        await TryAnswerCallbackAsync(callback.Id, AnswerFor(result), cancellationToken);
    }

    private async Task TryAnswerCallbackAsync(
        string callbackQueryId,
        string text,
        CancellationToken cancellationToken)
    {
        try
        {
            await telegram.AnswerCallbackAsync(callbackQueryId, text, cancellationToken);
        }
        catch (TelegramDeliveryException exception)
        {
            // The booking transaction is authoritative. Returning a webhook
            // error here would replay an already-applied action merely because
            // its short-lived UI notification could not be displayed.
            logger.LogWarning(exception, "Telegram callback acknowledgement could not be delivered");
        }
    }

    private static string AnswerFor(OfferActionResult result) => result switch
    {
        OfferActionResult.Confirmed => "✅ შეკვეთა დადასტურებულია.",
        OfferActionResult.Declined => "❌ უარი დაფიქსირდა.",
        OfferActionResult.DateConflict => "⚠️ ამ თარიღზე უკვე გაქვთ მგზავრობა.",
        OfferActionResult.DateUnavailable => "⚠️ ეს თარიღი თქვენს კალენდარში დაბლოკილია.",
        OfferActionResult.AlreadyTaken => "⛔ შეკვეთა უკვე აღებულია.",
        OfferActionResult.AlreadyClosed => "⌛ შეკვეთა უკვე დახურულია.",
        OfferActionResult.AlreadyResponded => "ℹ️ პასუხი უკვე დაფიქსირებულია.",
        _ => "მოქმედება დასრულებულია.",
    };

    private static bool TryReadStartParameter(string? text, out string parameter)
    {
        parameter = string.Empty;
        if (string.IsNullOrWhiteSpace(text))
        {
            return false;
        }

        var parts = text.Split(' ', 2, StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries);
        if (parts.Length != 2 || !parts[0].StartsWith("/start", StringComparison.Ordinal))
        {
            return false;
        }

        parameter = parts[1];
        return true;
    }

    private static bool TryReadOfferAction(string? data, out long offerId, out string action)
    {
        offerId = 0;
        action = string.Empty;
        var parts = data?.Split(':');
        if (parts is not ["offer", var id, var parsedAction]
            || !long.TryParse(id, out offerId)
            || parsedAction is not ("confirm" or "decline"))
        {
            return false;
        }

        action = parsedAction;
        return true;
    }
}
