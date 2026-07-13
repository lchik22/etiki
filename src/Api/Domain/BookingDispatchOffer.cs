namespace Api.Domain;

public enum DispatchOfferStatus
{
    /// <summary>Sent (or queued to send) and awaiting the driver's response.</summary>
    Pending = 1,

    /// <summary>This driver won the booking.</summary>
    Confirmed = 2,

    /// <summary>The driver declined, or the confirmation attempt hit a schedule conflict.</summary>
    Declined = 3,

    /// <summary>Another driver took the booking, or this driver became unavailable by winning elsewhere.</summary>
    Superseded = 4,

    /// <summary>The offer was still open when the booking left the confirmation window.</summary>
    Expired = 5,

    /// <summary>The dispatch message could not be delivered; ops is alerted to follow up.</summary>
    SendFailed = 6,
}

public static class OfferDeclineReasons
{
    /// <summary>The driver already holds a confirmed booking on the same travel date.</summary>
    public const string DateConflict = "date_conflict";

    /// <summary>The driver blocked the travel date after the offer was created.</summary>
    public const string AvailabilityConflict = "availability_conflict";
}

public static class OfferNotes
{
    /// <summary>The offer row was created or repurposed by an admin reassignment, not by dispatch.</summary>
    public const string AdminReassign = "admin_reassign";
}

/// <summary>
/// One driver's copy of a dispatch request — direct dispatch creates one row,
/// broadcast one per eligible driver. Driver responses live here and only
/// here; the booking's own status is mutated solely by the state-machine
/// service. Duplicate or late responses are answered from the current status
/// of this row, never by a second state change.
/// </summary>
public class BookingDispatchOffer
{
    public long Id { get; set; }

    public long BookingId { get; set; }

    public Booking Booking { get; set; } = null!;

    public long DriverId { get; set; }

    public Driver Driver { get; set; } = null!;

    public DispatchOfferStatus Status { get; set; } = DispatchOfferStatus.Pending;

    public DateTime SentAtUtc { get; set; } = DateTime.UtcNow;

    /// <summary>Set when the still-pending reminder went out, so the sweep pings once.</summary>
    public DateTime? RemindedAtUtc { get; set; }

    public DateTime? RespondedAtUtc { get; set; }

    /// <summary>Telegram id of the dispatch card, used to edit it and to key late callbacks.</summary>
    public long? TelegramMessageId { get; set; }

    /// <summary>Why a declined offer was declined; null for a plain driver decline.</summary>
    public string? DeclineReason { get; set; }

    /// <summary>How an unusual row came to exist, e.g. created by an admin reassignment.</summary>
    public string? Note { get; set; }
}
