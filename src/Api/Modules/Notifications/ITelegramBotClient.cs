namespace Api.Modules.Notifications;

public sealed record TelegramInlineButton(string Text, string CallbackData);

public sealed record TelegramMessage(
    long ChatId,
    string Text,
    IReadOnlyList<TelegramInlineButton> Buttons);

public interface ITelegramBotClient
{
    Task<long> SendMessageAsync(TelegramMessage message, CancellationToken cancellationToken = default);
}

public sealed class TelegramDeliveryException(string message) : Exception(message);
