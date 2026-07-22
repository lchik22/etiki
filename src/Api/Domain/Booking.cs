namespace Api.Domain;

public enum BookingStatus
{
    /// <summary>Awaiting online payment resolution before dispatch.</summary>
    PendingPayment = 1,

    /// <summary>Dispatched to drivers; awaiting a confirmation within the configured window.</summary>
    PendingConfirmation = 2,

    /// <summary>A driver has committed to the trip.</summary>
    Confirmed = 3,

    /// <summary>The chosen driver declined a direct dispatch. Terminal.</summary>
    Declined = 4,

    /// <summary>The confirmation window ended, or every broadcast offer was declined. Terminal.</summary>
    Expired = 5,

    /// <summary>Payment was never completed within the abandon window. Terminal.</summary>
    Abandoned = 6,

    /// <summary>Cancelled by the traveler via a signed manage link (or by admin on their behalf). Terminal.</summary>
    CancelledByTraveler = 7,

    /// <summary>Driver-caused cancellation, executed by admin on the driver's behalf. Terminal.</summary>
    CancelledByDriver = 8,

    /// <summary>The trip happened; closed automatically after pickup or by admin. Terminal.</summary>
    Completed = 9,
}

public enum BookingSource
{
    /// <summary>Submitted by a traveler through the public site.</summary>
    Web = 1,

    /// <summary>Created by admin in the console, e.g. from a WhatsApp or Instagram order.</summary>
    Manual = 2,
}

public enum PaymentMethod
{
    /// <summary>Paid through the platform's online checkout.</summary>
    Online = 1,

    /// <summary>Settled outside the platform, typically cash handed to the driver.</summary>
    Offline = 2,
}

/// <summary>
/// Who physically receives the trip money. Offline bookings invert the money
/// flow: the driver holds the gross in cash and owes the platform its
/// commission, so their payout line for such a booking is negative.
/// </summary>
public enum CollectedBy
{
    Platform = 1,
    Driver = 2,
}

public enum DispatchMode
{
    /// <summary>The request goes to one chosen driver.</summary>
    Direct = 1,

    /// <summary>The request goes to every eligible driver; the first confirmation wins.</summary>
    Broadcast = 2,
}

/// <summary>
/// A trip request and its lifecycle. Status is mutated exclusively by the
/// booking state-machine service, which records every change in
/// <see cref="BookingStateTransition"/>; nothing else may write it.
/// </summary>
public class Booking
{
    public long Id { get; set; }

    /// <summary>
    /// Human-facing reference like GT-2026-000123, used in emails and support
    /// conversations so travelers never need internal ids.
    /// </summary>
    public string PublicCode { get; set; } = null!;

    public long RouteProductId { get; set; }

    public RouteProduct RouteProduct { get; set; } = null!;

    /// <summary>Local trip date in Georgia; a driver may hold one confirmed booking per date.</summary>
    public DateOnly TravelDate { get; set; }

    /// <summary>Local pickup time in Georgia (Asia/Tbilisi).</summary>
    public TimeOnly PickupTime { get; set; }

    /// <summary>
    /// The pickup instant in UTC, derived from <see cref="TravelDate"/> and
    /// <see cref="PickupTime"/> via <see cref="SetPickup"/>. Every time-based
    /// rule (trip reminders, auto-completion, refund tiers) keys off this
    /// single value.
    /// </summary>
    public DateTime PickupAtUtc { get; set; }

    public string PickupText { get; set; } = null!;

    public string? DropoffText { get; set; }

    public long VehicleClassId { get; set; }

    public VehicleClass VehicleClass { get; set; } = null!;

    public int Pax { get; set; }

    public string? FlightNumber { get; set; }

    public string? Notes { get; set; }

    /// <summary>Internal operations notes; never shown to the traveler.</summary>
    public string? AdminNotes { get; set; }

    public string ContactName { get; set; } = null!;

    public string ContactEmail { get; set; } = null!;

    public string ContactPhone { get; set; } = null!;

    /// <summary>Locale the traveler booked in; lifecycle emails render in it.</summary>
    public string Locale { get; set; } = "en";

    public BookingStatus Status { get; set; }

    /// <summary>
    /// Instant the current status was entered. Window rules — confirmation
    /// expiry, ops escalation, payment abandonment — measure from this anchor,
    /// so the clock starts at state entry rather than at submission.
    /// </summary>
    public DateTime StatusChangedAtUtc { get; set; }

    public BookingSource Source { get; set; }

    public PaymentMethod PaymentMethod { get; set; }

    public CollectedBy CollectedBy { get; set; }

    public DispatchMode DispatchMode { get; set; }

    /// <summary>
    /// The traveler-selected driver for direct dispatch. This is retained while
    /// checkout is pending; the committed <see cref="DriverId"/> remains unset
    /// until that driver actually confirms the offer.
    /// </summary>
    public long? RequestedDriverId { get; set; }

    public Driver? RequestedDriver { get; set; }

    /// <summary>The committed driver; set when the booking is confirmed, never at dispatch.</summary>
    public long? DriverId { get; set; }

    public Driver? Driver { get; set; }

    /// <summary>
    /// The quoted price breakdown frozen at submission, so later catalog price
    /// changes never alter what the traveler was promised.
    /// </summary>
    public string PriceSnapshotJson { get; set; } = null!;

    /// <summary>
    /// Commission percentage frozen when the booking is confirmed. Earnings and
    /// payouts read only this value, so a later rate change never rewrites
    /// recorded history. Null until confirmation.
    /// </summary>
    public decimal? CommissionPct { get; set; }

    public int TotalTetri { get; set; }

    /// <summary>Set when the overdue-confirmation alert went to ops, so the sweep fires it once.</summary>
    public DateTime? EscalatedAtUtc { get; set; }

    /// <summary>Set when the day-before trip reminder went out, so the sweep fires it once.</summary>
    public DateTime? T24ReminderSentAtUtc { get; set; }

    /// <summary>Set when the post-trip review invitation went out, so the sweep fires it once.</summary>
    public DateTime? ReviewEmailSentAtUtc { get; set; }

    /// <summary>
    /// Marks that traveler contact and free-text fields were irreversibly
    /// anonymized. Guest credentials and delayed customer messages become inert.
    /// </summary>
    public DateTime? PersonalDataErasedAtUtc { get; set; }

    public List<BookingAddOn> AddOns { get; set; } = [];

    /// <summary>Present only for platform-collected online bookings.</summary>
    public Payment? Payment { get; set; }

    public DateTime CreatedAtUtc { get; set; } = DateTime.UtcNow;

    public DateTime UpdatedAtUtc { get; set; } = DateTime.UtcNow;

    /// <summary>
    /// Sets the trip date and pickup time together with the derived UTC pickup
    /// instant. The only way pickup details may be written, so the three fields
    /// can never disagree.
    /// </summary>
    public void SetPickup(DateOnly travelDate, TimeOnly pickupTime)
    {
        TravelDate = travelDate;
        PickupTime = pickupTime;
        PickupAtUtc = TbilisiTime.ToUtc(travelDate, pickupTime);
    }
}
