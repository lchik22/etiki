using System.Collections.Concurrent;
using Api.Domain;
using Api.Infrastructure.Outbox;
using Api.Modules.Notifications;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace Api.Tests;

/// <summary>
/// A configurable outbox handler for a synthetic message type: it can be told
/// to fail its next N deliveries, and it counts business-level deliveries so a
/// redelivered message that runs the handler more than once is still proven to
/// take effect exactly once.
/// </summary>
public sealed class ScriptedOutboxHandler : IOutboxMessageHandler
{
    public const string MessageType = "test.scripted";

    private int _failuresRemaining;
    private int _deliveries;
    private int _attempts;
    private readonly ConcurrentDictionary<long, byte> _deliveredMessageIds = new();
    private TaskCompletionSource _delivered = new(TaskCreationOptions.RunContinuationsAsynchronously);

    public string Type => MessageType;

    /// <summary>Times the handler actually took effect (excludes failed attempts).</summary>
    public int Deliveries => Volatile.Read(ref _deliveries);

    /// <summary>Total handler invocations, successful or not.</summary>
    public int Attempts => Volatile.Read(ref _attempts);

    /// <summary>Completes the first time a delivery succeeds.</summary>
    public Task Delivered => _delivered.Task;

    public void Reset(int failNext = 0)
    {
        Interlocked.Exchange(ref _failuresRemaining, failNext);
        Interlocked.Exchange(ref _deliveries, 0);
        Interlocked.Exchange(ref _attempts, 0);
        _deliveredMessageIds.Clear();
        _delivered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
    }

    public Task HandleAsync(OutboxMessage message, CancellationToken cancellationToken)
    {
        Interlocked.Increment(ref _attempts);

        // The message id is the business idempotency key. Recording the effect
        // before the scripted failure exercises the real crash window: the
        // external effect succeeded, but the outbox attempt is redelivered.
        if (_deliveredMessageIds.TryAdd(message.Id, 0))
        {
            Interlocked.Increment(ref _deliveries);
            _delivered.TrySetResult();
        }

        if (Interlocked.Decrement(ref _failuresRemaining) >= 0)
        {
            throw new InvalidOperationException("Scripted failure after the business effect.");
        }
        return Task.CompletedTask;
    }
}

/// <summary>Captures ops alerts so tests can assert the after-N-failures escalation.</summary>
public sealed class RecordingOpsAlerter : IOpsAlerter
{
    private readonly ConcurrentQueue<string> _alerts = new();

    public IReadOnlyCollection<string> Alerts => _alerts;

    public void Clear() => _alerts.Clear();

    public Task AlertAsync(string message, CancellationToken cancellationToken = default)
    {
        _alerts.Enqueue(message);
        return Task.CompletedTask;
    }
}

/// <summary>
/// Postgres-backed factory for outbox tests. The scripted handler and a
/// recording ops alerter are shared singletons so a test can configure and
/// inspect them. Retry, alert-threshold, and batch options are pinned to small
/// deterministic values.
/// </summary>
public class OutboxProcessorApiFactory : PostgresApiFactory
{
    public ScriptedOutboxHandler Handler { get; } = new();

    public RecordingOpsAlerter OpsAlerts { get; } = new();

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        base.ConfigureWebHost(builder);
        builder.UseSetting("Outbox:RetryBaseDelaySeconds", "10");
        builder.UseSetting("Outbox:RetryMaxDelaySeconds", "40");
        builder.UseSetting("Outbox:AlertAfterAttempts", "3");
        builder.UseSetting("Outbox:MaxAttempts", "6");
        builder.UseSetting("Outbox:BatchSize", "2");
        builder.ConfigureTestServices(services =>
        {
            services.AddSingleton<IOutboxMessageHandler>(Handler);
            services.RemoveAll<IOpsAlerter>();
            services.AddSingleton<IOpsAlerter>(OpsAlerts);
        });
    }
}

/// <summary>Same wiring, but the hosted delivery loop runs — for the live nudge path.</summary>
public sealed class OutboxHostedApiFactory : OutboxProcessorApiFactory
{
    protected override bool RunOutboxProcessor => true;

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        base.ConfigureWebHost(builder);
        builder.UseSetting("Outbox:PollIntervalSeconds", "1");
    }
}
