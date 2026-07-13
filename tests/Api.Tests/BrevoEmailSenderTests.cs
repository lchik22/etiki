using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Api.Domain;
using Api.Infrastructure;
using Api.Modules.Notifications;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;

namespace Api.Tests;

[Collection(PostgresCollection.Name)]
public class BrevoEmailSenderTests(PostgresApiFactory factory)
{
    [Fact]
    public async Task SendAsync_ShouldPassDeliveryKey_AndLogProviderSuccess()
    {
        var handler = new StubHttpMessageHandler(_ => Task.FromResult(
            Response(HttpStatusCode.Created, new { messageId = "provider-message-1" })));
        var key = Guid.NewGuid().ToString();

        await WithSenderAsync(handler, sender => sender.SendAsync(Message(key)));

        handler.Calls.Should().Be(1);
        using var payload = JsonDocument.Parse(handler.RequestBody!);
        payload.RootElement.GetProperty("headers").GetProperty("idempotencyKey")
            .GetString().Should().Be(key);
        payload.RootElement.GetProperty("to")[0].GetProperty("email")
            .GetString().Should().Be($"brevo-{key}@example.test");
        await WithDbAsync(async db =>
        {
            var log = await db.EmailLogs.SingleAsync(entry => entry.DeliveryKey == key);
            log.Status.Should().Be(EmailSendStatus.Sent);
            log.ProviderRef.Should().Be("provider-message-1");
        });
    }

    [Fact]
    public async Task SendAsync_ShouldTreatDuplicateKeyResponse_AsPriorSuccess()
    {
        var handler = new StubHttpMessageHandler(_ => Task.FromResult(
            Response(HttpStatusCode.BadRequest, new
            {
                code = "duplicate_parameter",
                message = "idempotency key already used",
            })));
        var key = Guid.NewGuid().ToString();

        await WithSenderAsync(handler, sender => sender.SendAsync(Message(key)));

        await WithDbAsync(async db =>
        {
            var log = await db.EmailLogs.SingleAsync(entry => entry.DeliveryKey == key);
            log.Status.Should().Be(EmailSendStatus.Sent);
            log.ProviderRef.Should().BeNull();
        });
    }

    [Fact]
    public async Task SendAsync_ShouldSkipProvider_WhenDeliveryKeyAlreadySucceededLocally()
    {
        var key = Guid.NewGuid().ToString();
        await WithDbAsync(async db =>
        {
            db.EmailLogs.Add(new EmailLog
            {
                To = $"brevo-{key}@example.test",
                Template = "booking-test",
                DeliveryKey = key,
                Status = EmailSendStatus.Sent,
                AtUtc = DateTime.UtcNow,
            });
            await db.SaveChangesAsync();
        });
        var handler = new StubHttpMessageHandler(_ => throw new InvalidOperationException(
            "The provider must not be called for a completed delivery key."));

        await WithSenderAsync(handler, sender => sender.SendAsync(Message(key)));

        handler.Calls.Should().Be(0);
    }

    [Fact]
    public async Task SendAsync_ShouldLogFailedAttempt_AndRethrowProviderError()
    {
        var handler = new StubHttpMessageHandler(_ => Task.FromResult(
            Response(HttpStatusCode.ServiceUnavailable, new { code = "unavailable" })));
        var key = Guid.NewGuid().ToString();

        var action = () => WithSenderAsync(handler, sender => sender.SendAsync(Message(key)));

        await action.Should().ThrowAsync<HttpRequestException>();
        await WithDbAsync(async db =>
        {
            var log = await db.EmailLogs.SingleAsync(entry => entry.DeliveryKey == key);
            log.Status.Should().Be(EmailSendStatus.Failed);
            log.ProviderRef.Should().BeNull();
        });
    }

    private static EmailMessage Message(string key) => new(
        $"brevo-{key}@example.test",
        "Booking update",
        "<p>Booking update</p>",
        "booking-test",
        BookingId: 42,
        TextBody: "Booking update",
        DeliveryKey: key);

    private async Task WithSenderAsync(
        HttpMessageHandler handler,
        Func<BrevoEmailSender, Task> action)
    {
        using var scope = factory.Services.CreateScope();
        using var httpClient = new HttpClient(handler, disposeHandler: false);
        var sender = new BrevoEmailSender(
            httpClient,
            Configuration(),
            scope.ServiceProvider.GetRequiredService<AppDbContext>(),
            NullLogger<BrevoEmailSender>.Instance);
        await action(sender);
    }

    private async Task WithDbAsync(Func<AppDbContext, Task> action)
    {
        using var scope = factory.Services.CreateScope();
        await action(scope.ServiceProvider.GetRequiredService<AppDbContext>());
    }

    private static IConfiguration Configuration() => new ConfigurationBuilder()
        .AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["Email:BrevoApiKey"] = "test-key",
            ["Email:FromAddress"] = "bookings@example.test",
            ["Email:FromName"] = "ETIKI Test",
        })
        .Build();

    private static HttpResponseMessage Response(HttpStatusCode status, object body) => new(status)
    {
        Content = JsonContent.Create(body),
    };

    private sealed class StubHttpMessageHandler : HttpMessageHandler
    {
        private readonly Func<HttpRequestMessage, Task<HttpResponseMessage>> _handle;

        public StubHttpMessageHandler(Func<HttpRequestMessage, Task<HttpResponseMessage>> handle) =>
            _handle = handle;

        public int Calls { get; private set; }

        public string? RequestBody { get; private set; }

        protected override async Task<HttpResponseMessage> SendAsync(
            HttpRequestMessage request,
            CancellationToken cancellationToken)
        {
            Calls++;
            RequestBody = await request.Content!.ReadAsStringAsync(cancellationToken);
            return await _handle(request);
        }
    }
}
