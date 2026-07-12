namespace Api.Domain;

/// <summary>
/// The complete set of legal booking status transitions. Pure data: the
/// state-machine service consults it inside a transaction; tests enumerate it
/// exhaustively. Any (from, to) pair not listed here is illegal, no matter who
/// asks.
/// </summary>
public static class BookingTransitionMatrix
{
    private static readonly HashSet<(BookingStatus From, BookingStatus To)> Legal =
    [
        // Payment resolved — the confirmation window starts here.
        (BookingStatus.PendingPayment, BookingStatus.PendingConfirmation),
        // Checkout never completed within the abandon window.
        (BookingStatus.PendingPayment, BookingStatus.Abandoned),
        // A driver committed (first confirmation wins).
        (BookingStatus.PendingConfirmation, BookingStatus.Confirmed),
        // The chosen driver of a direct dispatch declined.
        (BookingStatus.PendingConfirmation, BookingStatus.Declined),
        // The confirmation window ended, or every broadcast offer was declined.
        (BookingStatus.PendingConfirmation, BookingStatus.Expired),
        // The traveler backed out before any driver committed — always fully refunded.
        (BookingStatus.PendingConfirmation, BookingStatus.CancelledByTraveler),
        // Admin reassigns the trip to another driver; the only legal self-transition.
        (BookingStatus.Confirmed, BookingStatus.Confirmed),
        (BookingStatus.Confirmed, BookingStatus.Completed),
        // The traveler cancelled a committed trip — the refund matrix applies.
        (BookingStatus.Confirmed, BookingStatus.CancelledByTraveler),
        // Driver-caused cancellation, executed by admin — always fully refunded.
        (BookingStatus.Confirmed, BookingStatus.CancelledByDriver),
    ];

    public static bool IsLegal(BookingStatus from, BookingStatus to) => Legal.Contains((from, to));

    /// <summary>States a booking may be created in: paid-checkout entry or straight to dispatch.</summary>
    public static bool IsInitial(BookingStatus status) =>
        status is BookingStatus.PendingPayment or BookingStatus.PendingConfirmation;

    public static bool IsTerminal(BookingStatus status) =>
        status is BookingStatus.Declined
            or BookingStatus.Expired
            or BookingStatus.Abandoned
            or BookingStatus.CancelledByTraveler
            or BookingStatus.CancelledByDriver
            or BookingStatus.Completed;
}
