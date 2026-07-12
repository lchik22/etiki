using System.Net.Http.Json;
using System.Text.Json;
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
            message.Buttons.Count == 0 ? null : ToMarkup(message.Buttons));
        var body = await PostAsync("sendMessage", payload, cancellationToken);
        if (!body.TryGetProperty("message_id", out var messageId))
        {
            throw new TelegramDeliveryException("Telegram sendMessage returned no message id.");
        }

        return messageId.GetInt64();
    }

    public async Task AnswerCallbackAsync(
        string callbackQueryId,
        string text,
        CancellationToken cancellationToken = default)
    {
        await PostAsync(
            "answerCallbackQuery",
            new AnswerCallbackRequest(callbackQueryId, text),
            cancellationToken);
    }

    public async Task EditMessageAsync(
        long chatId,
        long messageId,
        string text,
        CancellationToken cancellationToken = default)
    {
        await PostAsync(
            "editMessageText",
            new EditMessageRequest(chatId, messageId, text, "HTML", new InlineKeyboardMarkup([])),
            cancellationToken,
            allowNotModified: true);
    }

    public void Dispose() => httpClient.Dispose();

    private sealed record SendMessageRequest(
        [property: JsonPropertyName("chat_id")] long ChatId,
        [property: JsonPropertyName("text")] string Text,
        [property: JsonPropertyName("parse_mode")] string ParseMode,
        [property: JsonPropertyName("reply_markup")]
        [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
        InlineKeyboardMarkup? ReplyMarkup);

    private sealed record AnswerCallbackRequest(
        [property: JsonPropertyName("callback_query_id")] string CallbackQueryId,
        [property: JsonPropertyName("text")] string Text);

    private sealed record EditMessageRequest(
        [property: JsonPropertyName("chat_id")] long ChatId,
        [property: JsonPropertyName("message_id")] long MessageId,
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
        [property: JsonPropertyName("result")] JsonElement Result,
        [property: JsonPropertyName("error_code")] int? ErrorCode,
        [property: JsonPropertyName("description")] string? Description);

    private static InlineKeyboardMarkup ToMarkup(IReadOnlyList<TelegramInlineButton> buttons) => new([
        buttons.Select(button => new InlineKeyboardButton(button.Text, button.CallbackData)).ToArray(),
    ]);

    private async Task<JsonElement> PostAsync(
        string method,
        object payload,
        CancellationToken cancellationToken,
        bool allowNotModified = false)
    {
        var token = options.Value.BotToken;
        if (string.IsNullOrWhiteSpace(token))
        {
            throw new TelegramDeliveryException("Telegram bot token is not configured.");
        }

        try
        {
            using var response = await httpClient.PostAsJsonAsync(
                $"bot{Uri.EscapeDataString(token)}/{method}", payload, cancellationToken);
            var body = await response.Content.ReadFromJsonAsync<TelegramResponse>(cancellationToken);
            if (allowNotModified
                && body is { Ok: false, ErrorCode: 400 }
                && body.Description?.Contains("message is not modified", StringComparison.OrdinalIgnoreCase) == true)
            {
                return default;
            }

            if (!response.IsSuccessStatusCode || body is null || !body.Ok)
            {
                var errorCode = body?.ErrorCode ?? (int)response.StatusCode;
                throw new TelegramDeliveryException($"Telegram rejected {method} with error code {errorCode}.");
            }

            return body.Result;
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            throw new TelegramDeliveryException($"Telegram {method} timed out.");
        }
        catch (HttpRequestException)
        {
            // Do not retain the original exception: its request URI contains
            // the bot token and outbox errors are persisted and logged.
            throw new TelegramDeliveryException($"Telegram {method} transport failed.");
        }
    }
}
