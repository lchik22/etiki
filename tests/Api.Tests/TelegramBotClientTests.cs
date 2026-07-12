using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Api.Modules.Notifications;
using FluentAssertions;
using Microsoft.Extensions.Options;

namespace Api.Tests;

public class TelegramBotClientTests
{
    [Fact]
    public async Task SendMessage_ShouldUseBotApiShape_AndReturnProviderMessageId()
    {
        HttpRequestMessage? capturedRequest = null;
        string? capturedJson = null;
        var handler = new StubHttpMessageHandler(async (request, cancellationToken) =>
        {
            capturedRequest = request;
            capturedJson = await request.Content!.ReadAsStringAsync(cancellationToken);
            return new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = JsonContent.Create(new
                {
                    ok = true,
                    result = new { message_id = 4321 },
                }),
            };
        });
        using var client = CreateClient("123:secret", handler);

        var messageId = await client.SendMessageAsync(new TelegramMessage(
            9988,
            "<b>Request</b>",
            [new TelegramInlineButton("Confirm", "offer:7:confirm")]));

        messageId.Should().Be(4321);
        capturedRequest!.Method.Should().Be(HttpMethod.Post);
        capturedRequest.RequestUri!.AbsolutePath.Should().EndWith("/sendMessage");
        using var payload = JsonDocument.Parse(capturedJson!);
        payload.RootElement.GetProperty("chat_id").GetInt64().Should().Be(9988);
        payload.RootElement.GetProperty("parse_mode").GetString().Should().Be("HTML");
        var button = payload.RootElement.GetProperty("reply_markup")
            .GetProperty("inline_keyboard")[0][0];
        button.GetProperty("callback_data").GetString().Should().Be("offer:7:confirm");
    }

    [Fact]
    public async Task SendMessage_ShouldNotExposeBotToken_WhenTransportExceptionContainsRequestUri()
    {
        const string token = "123:super-secret";
        var handler = new StubHttpMessageHandler((request, _) =>
            throw new HttpRequestException($"Failed request to {request.RequestUri}"));
        using var client = CreateClient(token, handler);

        var act = () => client.SendMessageAsync(new TelegramMessage(1, "Request", []));

        var exception = await act.Should().ThrowAsync<TelegramDeliveryException>();
        exception.Which.ToString().Should().NotContain(token);
        exception.Which.InnerException.Should().BeNull();
    }

    private static TelegramBotClient CreateClient(string token, HttpMessageHandler handler) => new(
        Options.Create(new TelegramOptions { BotToken = token }),
        new HttpClient(handler) { BaseAddress = new Uri("https://api.telegram.org/") });

    private sealed class StubHttpMessageHandler(
        Func<HttpRequestMessage, CancellationToken, Task<HttpResponseMessage>> handle) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(
            HttpRequestMessage request,
            CancellationToken cancellationToken) => handle(request, cancellationToken);
    }
}
