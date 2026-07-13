using System.Net;
using Microsoft.Extensions.Options;

namespace Api.Modules.Notifications;

/// <summary>Sends plain-text operational alerts to the configured Telegram chat.</summary>
public sealed class TelegramOpsAlerter(
    ITelegramBotClient telegram,
    IOptions<TelegramOptions> options) : IOpsAlerter
{
    public async Task AlertAsync(string message, CancellationToken cancellationToken = default)
    {
        var chatId = options.Value.OpsChatId
            ?? throw new InvalidOperationException("Telegram ops chat is not configured.");
        await telegram.SendMessageAsync(
            new TelegramMessage(chatId, WebUtility.HtmlEncode(message), []),
            cancellationToken);
    }
}
