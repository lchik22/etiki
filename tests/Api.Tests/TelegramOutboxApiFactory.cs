using System.Collections.Concurrent;
using Api.Modules.Notifications;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace Api.Tests;

public sealed record RecordedTelegramDelivery(long MessageId, TelegramMessage Message);

public sealed record RecordedTelegramAnswer(string CallbackQueryId, string Text);

public sealed record RecordedTelegramEdit(long ChatId, long MessageId, string Text);

public sealed class RecordingTelegramBotClient : ITelegramBotClient
{
    private readonly ConcurrentQueue<RecordedTelegramDelivery> _deliveries = new();
    private readonly ConcurrentQueue<RecordedTelegramAnswer> _answers = new();
    private readonly ConcurrentQueue<RecordedTelegramEdit> _edits = new();
    private int _failuresRemaining;
    private int _failAfterEffect;
    private int _calls;
    private int _answerFailuresRemaining;
    private long _nextMessageId = 1000;

    public IReadOnlyCollection<RecordedTelegramDelivery> Deliveries => _deliveries;

    public int Calls => Volatile.Read(ref _calls);

    public IReadOnlyCollection<RecordedTelegramAnswer> Answers => _answers;

    public IReadOnlyCollection<RecordedTelegramEdit> Edits => _edits;

    public void Reset()
    {
        _deliveries.Clear();
        _answers.Clear();
        _edits.Clear();
        Interlocked.Exchange(ref _failuresRemaining, 0);
        Interlocked.Exchange(ref _failAfterEffect, 0);
        Interlocked.Exchange(ref _calls, 0);
        Interlocked.Exchange(ref _answerFailuresRemaining, 0);
        Interlocked.Exchange(ref _nextMessageId, 1000);
    }

    public void FailNext(int count, bool afterEffect = false)
    {
        Interlocked.Exchange(ref _failuresRemaining, count);
        Interlocked.Exchange(ref _failAfterEffect, afterEffect ? 1 : 0);
    }

    public void FailNextAnswers(int count) =>
        Interlocked.Exchange(ref _answerFailuresRemaining, count);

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

    public Task AnswerCallbackAsync(
        string callbackQueryId,
        string text,
        CancellationToken cancellationToken = default)
    {
        if (Interlocked.Decrement(ref _answerFailuresRemaining) >= 0)
        {
            throw new TelegramDeliveryException("Scripted callback acknowledgement failure.");
        }

        _answers.Enqueue(new RecordedTelegramAnswer(callbackQueryId, text));
        return Task.CompletedTask;
    }

    public Task EditMessageAsync(
        long chatId,
        long messageId,
        string text,
        CancellationToken cancellationToken = default)
    {
        _edits.Enqueue(new RecordedTelegramEdit(chatId, messageId, text));
        return Task.CompletedTask;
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
        builder.UseSetting("Telegram:BotUsername", "etiki_test_bot");
        builder.UseSetting("Telegram:WebhookSecret", "test-webhook-secret");
        builder.UseSetting("Telegram:LinkCodeLifetimeMinutes", "10");
        builder.ConfigureTestServices(services =>
        {
            services.RemoveAll<ITelegramBotClient>();
            services.AddSingleton<ITelegramBotClient>(Telegram);
            services.RemoveAll<IOpsAlerter>();
            services.AddSingleton<IOpsAlerter>(OpsAlerts);
        });
    }
}
