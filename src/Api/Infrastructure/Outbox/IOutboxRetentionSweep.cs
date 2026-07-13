namespace Api.Infrastructure.Outbox;

public interface IOutboxRetentionSweep
{
    Task<int> PurgeProcessedAsync(CancellationToken cancellationToken = default);
}
