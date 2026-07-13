using Api.Infrastructure;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace Api.Infrastructure.Outbox;

public sealed class OutboxRetentionSweep(
    AppDbContext db,
    IOptions<OutboxOptions> options,
    TimeProvider timeProvider) : IOutboxRetentionSweep
{
    public Task<int> PurgeProcessedAsync(CancellationToken cancellationToken = default)
    {
        var cutoff = timeProvider.GetUtcNow().UtcDateTime.AddDays(-options.Value.RetentionDays);
        return db.OutboxMessages
            .Where(message => message.ProcessedAtUtc != null && message.ProcessedAtUtc <= cutoff)
            .ExecuteDeleteAsync(cancellationToken);
    }
}
