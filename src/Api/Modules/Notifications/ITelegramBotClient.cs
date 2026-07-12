namespace Api.Modules.Notifications;

public sealed record TelegramInlineButton(string Text, string CallbackData);

public sealed record TelegramMessage(
    long ChatId,
    string Text,
    IReadOnlyList<TelegramInlineButton> Buttons);

public interface ITelegramBotClient
{
    Task<long> SendMessageAsync(TelegramMessage message, CancellationToken cancellationToken = default);

    Task AnswerCallbackAsync(
        string callbackQueryId,
        string text,
        CancellationToken cancellationToken = default);

    Task EditMessageAsync(
        long chatId,
        long messageId,
        string text,
        CancellationToken cancellationToken = default);
}

public sealed class TelegramDeliveryException(string message) : Exception(message);
