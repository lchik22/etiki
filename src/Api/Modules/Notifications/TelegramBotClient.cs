using System.Net.Http.Json;
using System.Text.Json.Serialization;
using Microsoft.Extensions.Options;

namespace Api.Modules.Notifications;

/// <summary>
/// Minimal Telegram Bot API client. It owns its HTTP client so framework HTTP
/// logging never prints the token-bearing request path.
/// </summary>
public sealed class TelegramBotClient(
    IOptions<TelegramOptions> options,
    HttpClient httpClient) : ITelegramBotClient, IDisposable
{
    public async Task<long> SendMessageAsync(
        TelegramMessage message,
        CancellationToken cancellationToken = default)
    {
        var token = options.Value.BotToken;
        if (string.IsNullOrWhiteSpace(token))
        {
            throw new TelegramDeliveryException("Telegram bot token is not configured.");
        }

        var payload = new SendMessageRequest(
            message.ChatId,
            message.Text,
            "HTML",
            new InlineKeyboardMarkup([
                message.Buttons.Select(button => new InlineKeyboardButton(button.Text, button.CallbackData)).ToArray(),
            ]));

        try
        {
            using var response = await httpClient.PostAsJsonAsync(
                $"bot{Uri.EscapeDataString(token)}/sendMessage", payload, cancellationToken);
            var body = await response.Content.ReadFromJsonAsync<TelegramResponse>(cancellationToken);
            if (!response.IsSuccessStatusCode || body is null || !body.Ok || body.Result is null)
            {
                var errorCode = body?.ErrorCode ?? (int)response.StatusCode;
                throw new TelegramDeliveryException($"Telegram rejected sendMessage with error code {errorCode}.");
            }

            return body.Result.MessageId;
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            throw new TelegramDeliveryException("Telegram sendMessage timed out.");
        }
        catch (HttpRequestException)
        {
            // Do not retain the original exception: its request URI contains
            // the bot token and outbox errors are persisted and logged.
            throw new TelegramDeliveryException("Telegram sendMessage transport failed.");
        }
    }

    public void Dispose() => httpClient.Dispose();

    private sealed record SendMessageRequest(
        [property: JsonPropertyName("chat_id")] long ChatId,
        [property: JsonPropertyName("text")] string Text,
        [property: JsonPropertyName("parse_mode")] string ParseMode,
        [property: JsonPropertyName("reply_markup")] InlineKeyboardMarkup ReplyMarkup);

    private sealed record InlineKeyboardMarkup(
        [property: JsonPropertyName("inline_keyboard")] InlineKeyboardButton[][] InlineKeyboard);

    private sealed record InlineKeyboardButton(
        [property: JsonPropertyName("text")] string Text,
        [property: JsonPropertyName("callback_data")] string CallbackData);

    private sealed record TelegramResponse(
        [property: JsonPropertyName("ok")] bool Ok,
        [property: JsonPropertyName("result")] TelegramResult? Result,
        [property: JsonPropertyName("error_code")] int? ErrorCode);

    private sealed record TelegramResult(
        [property: JsonPropertyName("message_id")] long MessageId);
}
