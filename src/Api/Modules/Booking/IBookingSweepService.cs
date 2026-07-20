namespace Api.Modules.Booking;

/// <summary>
/// Finds time-window work in bounded batches. Every method is safe to run
/// repeatedly; persisted markers or lifecycle state make completed work inert.
/// </summary>
public interface IBookingSweepService
{
    Task<int> SendDispatchRemindersAsync(CancellationToken cancellationToken = default);

    Task<int> EscalatePendingConfirmationsAsync(CancellationToken cancellationToken = default);

    Task<int> ExpirePendingConfirmationsAsync(CancellationToken cancellationToken = default);

    Task<int> AbandonPendingPaymentsAsync(CancellationToken cancellationToken = default);

    Task<int> SendTripRemindersAsync(CancellationToken cancellationToken = default);

    Task<int> CompleteTripsAsync(CancellationToken cancellationToken = default);
}
