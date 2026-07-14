using Api.Domain;

namespace Api.Modules.Booking;

/// <summary>
/// Outcome of a driver's response to a dispatch offer. Duplicate and late
/// responses resolve to an "already …" value read from current state — they
/// never cause a second state change, so the messaging layer can answer any
/// replayed callback truthfully.
/// </summary>
public enum OfferActionResult
{
    /// <summary>This response confirmed the booking; the driver won it.</summary>
    Confirmed = 1,

    /// <summary>This response recorded the driver's decline.</summary>
    Declined = 2,

    /// <summary>The driver already holds a confirmed booking on the same travel date.</summary>
    DateConflict = 3,

    /// <summary>Another driver holds the booking, or this offer was withdrawn.</summary>
    AlreadyTaken = 4,

    /// <summary>The booking expired or was cancelled before the response arrived.</summary>
    AlreadyClosed = 5,

    /// <summary>A duplicate of a response this driver already gave.</summary>
    AlreadyResponded = 6,

    /// <summary>The driver blocked the travel date after receiving the offer.</summary>
    DateUnavailable = 7,
}

public enum BookingCancelOutcome
{
    Cancelled = 1,

    /// <summary>The booking is already in the requested cancelled state; nothing changed.</summary>
    AlreadyCancelled = 2,

    /// <summary>The booking's current status does not permit this cancellation.</summary>
    NotAllowed = 3,
}

public sealed record TravelerCancellationResult(
    BookingCancelOutcome Outcome,
    int? RefundTetri = null);

public enum ReassignOutcome
{
    Reassigned = 1,

    NotFound = 2,

    /// <summary>Only a confirmed booking can be reassigned.</summary>
    NotConfirmed = 3,

    /// <summary>The booking is already assigned to that driver.</summary>
    SameDriver = 4,

    /// <summary>The incoming driver does not exist or is not active.</summary>
    DriverNotEligible = 5,

    /// <summary>The incoming driver already has a confirmed booking on that date.</summary>
    DateConflict = 6,

    /// <summary>The incoming driver has blocked that date.</summary>
    DateUnavailable = 7,
}

/// <summary>
/// The single writer of booking status. Every method locks the booking row,
/// re-checks state under the lock, records the transition, and writes the
/// transition's side effects to the outbox in the same transaction. Nothing
/// outside this service — endpoints, sweeps, seeds, tests — may set a
/// booking's status directly.
/// </summary>
public interface IBookingStateMachine
{
    /// <summary>
    /// Persists a new booking in an initial status, assigns its public code,
    /// derives the UTC pickup instant and money-collection side, and records
    /// the creation in the transition history. Joins an open transaction on
    /// the current context if one exists, so callers can create the booking
    /// and its dispatch offers atomically.
    /// </summary>
    Task<Api.Domain.Booking> CreateAsync(Api.Domain.Booking booking, BookingActor actor, string? note = null, CancellationToken ct = default);

    /// <summary>
    /// A driver accepts an offer. First confirmation wins: the booking is
    /// confirmed with commission snapshotted, other open offers on it are
    /// superseded, and the driver's open offers on other same-date bookings
    /// are withdrawn with an ops alert. A same-date booking or availability
    /// conflict becomes a declined offer instead of an error.
    /// </summary>
    Task<OfferActionResult> ConfirmOfferAsync(long offerId, CancellationToken ct = default);

    /// <summary>
    /// A driver declines an offer. Direct dispatch declines the booking;
    /// a broadcast booking expires early once no open offers remain.
    /// </summary>
    Task<OfferActionResult> DeclineOfferAsync(long offerId, string? reason = null, CancellationToken ct = default);

    /// <summary>
    /// Traveler-initiated cancellation (possibly executed by admin on their
    /// behalf). The refund amount is calculated under the booking lock from
    /// the exact transition instant, unless an admin supplies an override, and
    /// persisted on the transition so an idempotent replay returns the same
    /// authoritative amount.
    /// </summary>
    Task<TravelerCancellationResult> CancelByTravelerAsync(
        long bookingId,
        BookingActor actor,
        string? note = null,
        int? refundOverrideTetri = null,
        CancellationToken ct = default);

    /// <summary>Driver-caused cancellation of a confirmed booking, executed by admin on the driver's behalf.</summary>
    Task<BookingCancelOutcome> CancelByDriverAsync(long bookingId, BookingActor actor, string? note = null, CancellationToken ct = default);

    /// <summary>
    /// Ends an overdue confirmation window: the booking expires and its open
    /// offers with it. Returns false without changes if the booking already
    /// left the window, so sweeps can call it blindly.
    /// </summary>
    Task<bool> ExpireAsync(long bookingId, CancellationToken ct = default);

    /// <summary>Closes a confirmed booking after the trip. Returns false without changes if not confirmed.</summary>
    Task<bool> CompleteAsync(long bookingId, BookingActor actor, CancellationToken ct = default);

    /// <summary>Marks a checkout that never completed. Returns false without changes if payment is not pending.</summary>
    Task<bool> AbandonAsync(long bookingId, CancellationToken ct = default);

    /// <summary>
    /// Moves a booking whose payment resolved into the confirmation window.
    /// Returns false without changes if payment is not pending.
    /// </summary>
    Task<bool> MarkPaymentSecuredAsync(long bookingId, string? note = null, CancellationToken ct = default);

    /// <summary>
    /// Admin moves a confirmed booking to another driver: the outgoing offer is
    /// superseded, the incoming driver gets a confirmed offer, commission is
    /// re-snapshotted, and the traveler is sent the updated driver details.
    /// </summary>
    Task<ReassignOutcome> ReassignAsync(long bookingId, long newDriverId, BookingActor actor, CancellationToken ct = default);
}
