using Api.Domain;
using Api.Infrastructure;
using Api.Infrastructure.Outbox;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace Api.Tests;

public class OutboxProcessorTests(OutboxProcessorApiFactory factory) : IClassFixture<OutboxProcessorApiFactory>, IAsyncLifetime
{
    /// <summary>Fresh handler counters, empty alert log, empty outbox before each test.</summary>
    private async Task ResetAsync(int failNext = 0)
    {
        factory.Handler.Reset(failNext);
        factory.OpsAlerts.Clear();
        using var scope = factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        await db.OutboxMessages.ExecuteDeleteAsync();
    }

    Task IAsyncLifetime.InitializeAsync() => ResetAsync();

    Task IAsyncLifetime.DisposeAsync() => Task.CompletedTask;

    private async Task<long> EnqueueAsync(string type, object payload)
    {
        using var scope = factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var message = OutboxMessage.Create(type, payload);
        db.OutboxMessages.Add(message);
        await db.SaveChangesAsync();
        return message.Id;
    }

    private async Task<int> ProcessDueAsync()
    {
        using var scope = factory.Services.CreateScope();
        var processor = scope.ServiceProvider.GetRequiredService<OutboxProcessor>();
        return await processor.ProcessDueAsync(CancellationToken.None);
    }

    private async Task<OutboxMessage> GetAsync(long id)
    {
        using var scope = factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        return await db.OutboxMessages.AsNoTracking().SingleAsync(m => m.Id == id);
    }

    /// <summary>Simulates the backoff window elapsing so a failed message is due again.</summary>
    private async Task MakeDueAsync(long id)
    {
        using var scope = factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var message = await db.OutboxMessages.SingleAsync(m => m.Id == id);
        message.NextAttemptAtUtc = DateTime.UtcNow.AddMinutes(-1);
        await db.SaveChangesAsync();
    }

    [Fact]
    public async Task ProcessDue_ShouldDeliverAndMarkProcessed_OnFirstSuccess()
    {
        var id = await EnqueueAsync(ScriptedOutboxHandler.MessageType, new { value = 1 });

        var claimed = await ProcessDueAsync();

        claimed.Should().Be(1);
        factory.Handler.Deliveries.Should().Be(1);
        var message = await GetAsync(id);
        message.ProcessedAtUtc.Should().NotBeNull();
        message.Attempts.Should().Be(1);
        message.NextAttemptAtUtc.Should().BeNull();
        message.LastError.Should().BeNull();

        (await ProcessDueAsync()).Should().Be(0, "a processed message is never claimed again");
    }

    [Fact]
    public async Task ProcessDue_ShouldRetryThenDeliverExactlyOnce_AfterTransientFailures()
    {
        await ResetAsync(failNext: 2);
        var id = await EnqueueAsync(ScriptedOutboxHandler.MessageType, new { value = 42 });

        // First two passes fail and reschedule.
        (await ProcessDueAsync()).Should().Be(1);
        var afterFirst = await GetAsync(id);
        afterFirst.ProcessedAtUtc.Should().BeNull();
        afterFirst.Attempts.Should().Be(1);
        afterFirst.NextAttemptAtUtc.Should().NotBeNull();
        afterFirst.LastError.Should().Contain("Scripted failure after the business effect");

        await MakeDueAsync(id);
        await ProcessDueAsync();
        (await GetAsync(id)).Attempts.Should().Be(2);

        // Third pass succeeds.
        await MakeDueAsync(id);
        await ProcessDueAsync();

        var delivered = await GetAsync(id);
        delivered.ProcessedAtUtc.Should().NotBeNull();
        delivered.Attempts.Should().Be(3);
        delivered.NextAttemptAtUtc.Should().BeNull();
        delivered.LastError.Should().BeNull("a delivered message no longer has an active delivery error");
        factory.Handler.Deliveries.Should().Be(1,
            "redelivery after a completed business effect is absorbed by the handler's idempotency key");

        (await ProcessDueAsync()).Should().Be(0);
        factory.Handler.Deliveries.Should().Be(1);
    }

    [Fact]
    public async Task ProcessDue_ShouldGrowBackoffDelay_AndCapIt_OnRepeatedFailure()
    {
        await ResetAsync(failNext: 10);
        var id = await EnqueueAsync(ScriptedOutboxHandler.MessageType, new { value = 7 });

        var delays = new List<double>();
        for (var attempt = 0; attempt < 4; attempt++)
        {
            await MakeDueAsync(id);
            var before = DateTime.UtcNow;
            await ProcessDueAsync();
            var message = await GetAsync(id);
            delays.Add((message.NextAttemptAtUtc!.Value - before).TotalSeconds);
        }

        // base 10s, doubling, capped at 40s: 10, 20, 40, 40.
        delays[0].Should().BeInRange(9, 14);
        delays[1].Should().BeInRange(19, 24);
        delays[2].Should().BeInRange(39, 44);
        delays[3].Should().BeInRange(39, 44);
        delays[1].Should().BeGreaterThan(delays[0]);
        delays[2].Should().BeGreaterThan(delays[1]);
    }

    [Fact]
    public async Task ProcessDue_ShouldAlertOnce_AtConfiguredFailureThreshold()
    {
        await ResetAsync(failNext: 10);
        var id = await EnqueueAsync(ScriptedOutboxHandler.MessageType, new { value = 9 });

        // Threshold is 3; no alert before it.
        await ProcessDueAsync();
        await MakeDueAsync(id);
        await ProcessDueAsync();
        factory.OpsAlerts.Alerts.Should().BeEmpty("attempts 1 and 2 are below the threshold");

        await MakeDueAsync(id);
        await ProcessDueAsync();
        factory.OpsAlerts.Alerts.Should().ContainSingle().Which.Should().Contain(id.ToString());

        // Retries continue but the alert does not repeat.
        await MakeDueAsync(id);
        await ProcessDueAsync();
        factory.OpsAlerts.Alerts.Should().HaveCount(1, "the escalation fires once, retries carry on beneath it");
        (await GetAsync(id)).ProcessedAtUtc.Should().BeNull();
    }

    [Fact]
    public async Task ProcessDue_ShouldStopRetryingAndAlert_WhenAttemptLimitReached()
    {
        // The handler never succeeds; MaxAttempts is pinned to 6 for this factory.
        await ResetAsync(failNext: 100);
        var id = await EnqueueAsync(ScriptedOutboxHandler.MessageType, new { value = 1 });

        (await ProcessDueAsync()).Should().Be(1); // attempt 1
        for (var i = 0; i < 5; i++)
        {
            await MakeDueAsync(id);
            await ProcessDueAsync(); // attempts 2..6
        }

        var exhausted = await GetAsync(id);
        exhausted.Attempts.Should().Be(6);
        exhausted.ProcessedAtUtc.Should().BeNull("an abandoned message is never marked processed");
        exhausted.NextAttemptAtUtc.Should().BeNull("an exhausted message schedules no further attempt");
        exhausted.LastError.Should().Contain("Scripted failure after the business effect");

        // Even made due again, a message at the attempt ceiling is never claimed.
        await MakeDueAsync(id);
        (await ProcessDueAsync()).Should().Be(0, "a message past its attempt limit is never claimed again");
        (await GetAsync(id)).Attempts.Should().Be(6, "no further delivery attempts run");

        // The threshold alert (at 3) and the abandonment alert (at 6) both fired.
        factory.OpsAlerts.Alerts.Should().HaveCount(2);
        factory.OpsAlerts.Alerts.Last().Should().Contain(id.ToString()).And.Contain("delivery limit");
    }

    [Fact]
    public async Task ProcessDue_ShouldRetryUnknownType_WithoutFailingThePass()
    {
        var id = await EnqueueAsync("test.unknown", new { value = 1 });

        var claimed = await ProcessDueAsync();

        claimed.Should().Be(1);
        var message = await GetAsync(id);
        message.ProcessedAtUtc.Should().BeNull();
        message.Attempts.Should().Be(1);
        message.NextAttemptAtUtc.Should().NotBeNull();
        message.LastError.Should().Contain("No handler registered");
    }

    [Fact]
    public async Task ProcessDue_ShouldNotDoubleClaim_UnderConcurrentWorkers()
    {
        var ids = new List<long>();
        for (var i = 0; i < 4; i++)
        {
            ids.Add(await EnqueueAsync(ScriptedOutboxHandler.MessageType, new { value = i }));
        }

        var claims = await Task.WhenAll(
            Task.Run(ProcessDueAsync),
            Task.Run(ProcessDueAsync));

        claims.Sum().Should().Be(4, "skip-locked claims are disjoint and cover every message once");
        factory.Handler.Deliveries.Should().Be(4, "no message is delivered twice");
        foreach (var id in ids)
        {
            (await GetAsync(id)).ProcessedAtUtc.Should().NotBeNull();
        }
    }
}

/// <summary>Proves the live hosted loop delivers a committed message when nudged.</summary>
public class OutboxHostedProcessorTests(OutboxHostedApiFactory factory) : IClassFixture<OutboxHostedApiFactory>
{
    [Fact]
    public async Task HostedLoop_ShouldDeliverMessage_WhenNudgedAfterCommit()
    {
        factory.Handler.Reset();
        using (var scope = factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            await db.OutboxMessages.ExecuteDeleteAsync();
            db.OutboxMessages.Add(OutboxMessage.Create(ScriptedOutboxHandler.MessageType, new { value = 1 }));
            await db.SaveChangesAsync();
        }

        factory.Services.GetRequiredService<IOutboxNudge>().Nudge();

        await factory.Handler.Delivered.WaitAsync(TimeSpan.FromSeconds(15));
        factory.Handler.Deliveries.Should().Be(1);
    }
}

public class OutboxNudgeTests
{
    [Fact]
    public async Task WaitAsync_ShouldReturnFalse_WhenNotNudgedWithinTimeout()
    {
        var nudge = new OutboxNudge();

        (await nudge.WaitAsync(TimeSpan.FromMilliseconds(50), CancellationToken.None)).Should().BeFalse();
    }

    [Fact]
    public async Task WaitAsync_ShouldReturnTrue_AfterNudge()
    {
        var nudge = new OutboxNudge();
        nudge.Nudge();

        (await nudge.WaitAsync(TimeSpan.FromSeconds(1), CancellationToken.None)).Should().BeTrue();
    }

    [Fact]
    public async Task Nudge_ShouldCoalesce_WhenSignaledRepeatedlyBeforeWait()
    {
        var nudge = new OutboxNudge();
        nudge.Nudge();
        nudge.Nudge();

        (await nudge.WaitAsync(TimeSpan.FromSeconds(1), CancellationToken.None)).Should().BeTrue();
        (await nudge.WaitAsync(TimeSpan.FromMilliseconds(50), CancellationToken.None))
            .Should().BeFalse("repeated nudges collapse into one pending wake-up");
    }
}
