namespace Api.Domain;

public enum BookingActorType
{
    /// <summary>A sweep or other automated process.</summary>
    System = 1,

    /// <summary>The traveler, acting through a signed manage link; no account required.</summary>
    Traveler = 2,

    /// <summary>A driver responding to a dispatch offer; the actor id is the driver id.</summary>
    Driver = 3,

    /// <summary>An admin console user; the actor id is the user id.</summary>
    Admin = 4,
}

/// <summary>Who performed a booking transition, for the audit trail.</summary>
public readonly record struct BookingActor(BookingActorType Type, long? Id = null)
{
    public static readonly BookingActor System = new(BookingActorType.System);

    public static readonly BookingActor Traveler = new(BookingActorType.Traveler);

    public static BookingActor ForDriver(long driverId) => new(BookingActorType.Driver, driverId);

    public static BookingActor ForAdmin(long userId) => new(BookingActorType.Admin, userId);
}

/// <summary>Well-known transition notes that tests and reports match on.</summary>
public static class BookingTransitionNotes
{
    /// <summary>A broadcast booking expired early because every offer was declined.</summary>
    public const string AllDeclined = "all_declined";
}

/// <summary>
/// A booking may only be moved between statuses along the transition matrix;
/// anything else is a programming error, not a business outcome.
/// </summary>
public class BookingTransitionException(BookingStatus? from, BookingStatus to)
    : InvalidOperationException($"Illegal booking transition: {from?.ToString() ?? "(new)"} -> {to}.")
{
    public BookingStatus? From { get; } = from;

    public BookingStatus To { get; } = to;
}

/// <summary>
/// Append-only record of every booking status change — the audit spine of the
/// booking lifecycle. Written exclusively by the state-machine service in the
/// same transaction as the status change itself.
/// </summary>
public class BookingStateTransition
{
    public long Id { get; set; }

    public long BookingId { get; set; }

    public Booking Booking { get; set; } = null!;

    /// <summary>Null on the row recording the booking's creation.</summary>
    public BookingStatus? FromStatus { get; set; }

    public BookingStatus ToStatus { get; set; }

    public BookingActorType ActorType { get; set; }

    /// <summary>Driver id for driver actors, user id for admins; null for system and guest travelers.</summary>
    public long? ActorId { get; set; }

    public string? Note { get; set; }

    /// <summary>
    /// Authoritative refund amount for cancellation transitions. Standard
    /// matrix amounts and admin overrides are stored here so retries and later
    /// payment execution never depend on a new calculation.
    /// </summary>
    public int? RefundTetri { get; set; }

    public DateTime AtUtc { get; set; } = DateTime.UtcNow;
}
