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

    [Fact]
    public async Task AnswerCallback_ShouldUseCallbackQueryContract()
    {
        HttpRequestMessage? capturedRequest = null;
        string? capturedJson = null;
        var handler = new StubHttpMessageHandler(async (request, cancellationToken) =>
        {
            capturedRequest = request;
            capturedJson = await request.Content!.ReadAsStringAsync(cancellationToken);
            return new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = JsonContent.Create(new { ok = true, result = true }),
            };
        });
        using var client = CreateClient("123:secret", handler);

        await client.AnswerCallbackAsync("callback-42", "Already handled");

        capturedRequest!.RequestUri!.AbsolutePath.Should().EndWith("/answerCallbackQuery");
        using var payload = JsonDocument.Parse(capturedJson!);
        payload.RootElement.GetProperty("callback_query_id").GetString().Should().Be("callback-42");
        payload.RootElement.GetProperty("text").GetString().Should().Be("Already handled");
    }

    [Fact]
    public async Task EditMessage_ShouldTreatAlreadyAppliedEdit_AsSuccess()
    {
        string? capturedJson = null;
        var handler = new StubHttpMessageHandler(async (request, cancellationToken) =>
        {
            capturedJson = await request.Content!.ReadAsStringAsync(cancellationToken);
            return new HttpResponseMessage(HttpStatusCode.BadRequest)
            {
                Content = JsonContent.Create(new
                {
                    ok = false,
                    error_code = 400,
                    description = "Bad Request: message is not modified",
                }),
            };
        });
        using var client = CreateClient("123:secret", handler);

        var act = () => client.EditMessageAsync(9988, 77, "<b>Already taken</b>");

        await act.Should().NotThrowAsync("replaying an outbox edit is idempotent");
        using var payload = JsonDocument.Parse(capturedJson!);
        payload.RootElement.GetProperty("chat_id").GetInt64().Should().Be(9988);
        payload.RootElement.GetProperty("message_id").GetInt64().Should().Be(77);
        payload.RootElement.GetProperty("reply_markup").GetProperty("inline_keyboard")
            .GetArrayLength().Should().Be(0, "handled cards no longer expose action buttons");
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
