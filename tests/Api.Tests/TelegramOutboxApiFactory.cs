using System.Collections.Concurrent;
using Api.Modules.Notifications;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace Api.Tests;

public sealed record RecordedTelegramDelivery(long MessageId, TelegramMessage Message);

public sealed class RecordingTelegramBotClient : ITelegramBotClient
{
    private readonly ConcurrentQueue<RecordedTelegramDelivery> _deliveries = new();
    private int _failuresRemaining;
    private int _failAfterEffect;
    private int _calls;
    private long _nextMessageId = 1000;

    public IReadOnlyCollection<RecordedTelegramDelivery> Deliveries => _deliveries;

    public int Calls => Volatile.Read(ref _calls);

    public void Reset()
    {
        _deliveries.Clear();
        Interlocked.Exchange(ref _failuresRemaining, 0);
        Interlocked.Exchange(ref _failAfterEffect, 0);
        Interlocked.Exchange(ref _calls, 0);
        Interlocked.Exchange(ref _nextMessageId, 1000);
    }

    public void FailNext(int count, bool afterEffect = false)
    {
        Interlocked.Exchange(ref _failuresRemaining, count);
        Interlocked.Exchange(ref _failAfterEffect, afterEffect ? 1 : 0);
    }

    public Task<long> SendMessageAsync(
        TelegramMessage message,
        CancellationToken cancellationToken = default)
    {
        Interlocked.Increment(ref _calls);
        var shouldFail = Interlocked.Decrement(ref _failuresRemaining) >= 0;
        if (shouldFail && Volatile.Read(ref _failAfterEffect) == 0)
        {
            throw new TelegramDeliveryException("Telegram rejected the scripted request.");
        }

        var messageId = Interlocked.Increment(ref _nextMessageId);
        _deliveries.Enqueue(new RecordedTelegramDelivery(messageId, message));
        if (shouldFail)
        {
            throw new TelegramDeliveryException("Telegram response was lost after scripted acceptance.");
        }

        return Task.FromResult(messageId);
    }
}

public sealed class TelegramOutboxApiFactory : PostgresApiFactory
{
    public RecordingTelegramBotClient Telegram { get; } = new();

    public RecordingOpsAlerter OpsAlerts { get; } = new();

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        base.ConfigureWebHost(builder);
        builder.UseSetting("Outbox:RetryBaseDelaySeconds", "10");
        builder.UseSetting("Outbox:RetryMaxDelaySeconds", "40");
        builder.UseSetting("Outbox:AlertAfterAttempts", "2");
        builder.ConfigureTestServices(services =>
        {
            services.RemoveAll<ITelegramBotClient>();
            services.AddSingleton<ITelegramBotClient>(Telegram);
            services.RemoveAll<IOpsAlerter>();
            services.AddSingleton<IOpsAlerter>(OpsAlerts);
        });
    }
}
