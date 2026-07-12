namespace Api.Modules.Booking;

public enum BookingDispatchOutcome
{
    Dispatched = 1,
    AlreadyDispatched = 2,
    BookingNotFound = 3,
    NotAwaitingConfirmation = 4,
    DirectDriverRequired = 5,
    NoEligibleDrivers = 6,
}

public sealed record BookingDispatchResult(BookingDispatchOutcome Outcome, int OfferCount);

/// <summary>
/// Selects eligible drivers and atomically creates their offer rows and
/// outbox-backed Telegram sends. A direct booking targets its selected driver;
/// a broadcast booking targets every eligible driver. The service joins an
/// existing transaction so submission can persist the booking and dispatch as
/// one unit; that caller owns the post-commit outbox nudge.
/// </summary>
public interface IBookingDispatchService
{
    Task<BookingDispatchResult> DispatchAsync(
        long bookingId,
        long? directDriverId = null,
        CancellationToken cancellationToken = default);
}
