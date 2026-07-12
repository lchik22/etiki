using Microsoft.Extensions.Options;

namespace Api.Infrastructure.Outbox;

/// <summary>
/// Hosts the outbox delivery loop: wake on a writer's nudge or at the poll
/// interval, then drain due messages until none remain. Failures of a whole
/// pass (database unreachable, for instance) are logged and retried on the
/// next wake-up — the loop itself never dies.
/// </summary>
public sealed class OutboxProcessorService(
    IServiceScopeFactory scopeFactory,
    IOutboxNudge nudge,
    IOptions<OutboxOptions> options,
    ILogger<OutboxProcessorService> logger) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        logger.LogInformation("Outbox processor started");
        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                await nudge.WaitAsync(
                    TimeSpan.FromSeconds(options.Value.PollIntervalSeconds), stoppingToken);

                int claimed;
                do
                {
                    await using var scope = scopeFactory.CreateAsyncScope();
                    var processor = scope.ServiceProvider.GetRequiredService<OutboxProcessor>();
                    claimed = await processor.ProcessDueAsync(stoppingToken);
                }
                while (claimed > 0 && !stoppingToken.IsCancellationRequested);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                // Shutting down; the unfinished batch was not committed and
                // will be redelivered on the next start.
            }
            catch (Exception ex)
            {
                // The poll wait above paces the retry; no extra delay needed.
                logger.LogError(ex, "Outbox delivery pass failed");
            }
        }
    }
}
