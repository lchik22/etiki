namespace Api.Infrastructure.Outbox;

/// <summary>
/// In-process wake-up signal from outbox writers to the processor, so a freshly
/// committed message is delivered in milliseconds instead of waiting out the
/// poll interval. Purely a latency optimization: the committed row is the
/// guarantee, and the poll delivers it even if a nudge is lost.
/// </summary>
public interface IOutboxNudge
{
    /// <summary>Signals that new messages were committed. Never blocks; repeat signals coalesce.</summary>
    void Nudge();

    /// <summary>Waits until nudged or the timeout elapses; consumes the pending signal.</summary>
    Task<bool> WaitAsync(TimeSpan timeout, CancellationToken cancellationToken);
}

public sealed class OutboxNudge : IOutboxNudge
{
    private readonly SemaphoreSlim _signal = new(0, 1);

    public void Nudge()
    {
        try
        {
            _signal.Release();
        }
        catch (SemaphoreFullException)
        {
            // A wake-up is already pending; further signals add nothing.
        }
    }

    public Task<bool> WaitAsync(TimeSpan timeout, CancellationToken cancellationToken) =>
        _signal.WaitAsync(timeout, cancellationToken);
}
