namespace Api.Domain;

/// <summary>
/// A weekly manual settlement ledger for one driver. The total is maintained
/// by the database from the signed item amounts; it may be negative when the
/// driver collected more platform commission than the platform owes them.
/// </summary>
public class Payout
{
    public const string UniquePeriodIndexName = "IX_Payouts_Driver_Period";
    public const string ValidPeriodConstraintName = "CK_Payouts_SevenDayPeriod";
    public const string SettlementConstraintName = "CK_Payouts_SettlementReference";

    public long Id { get; set; }

    public long DriverId { get; set; }

    public Driver Driver { get; set; } = null!;

    /// <summary>Monday in Georgia local time.</summary>
    public DateOnly PeriodFrom { get; set; }

    /// <summary>Sunday in Georgia local time.</summary>
    public DateOnly PeriodTo { get; set; }

    /// <summary>Database-maintained sum of all item net amounts.</summary>
    public int TotalTetri { get; set; }

    /// <summary>External bank transfer, incoming payment, or agreed offset reference.</summary>
    public string? BankReference { get; set; }

    public DateTime? PaidAtUtc { get; set; }

    public List<PayoutItem> Items { get; set; } = [];

    public DateTime CreatedAtUtc { get; set; } = DateTime.UtcNow;

    public DateTime UpdatedAtUtc { get; set; } = DateTime.UtcNow;
}

/// <summary>
/// An immutable copy of one booking's earned money line. Platform-collected
/// bookings have gross minus commission as net; driver-collected bookings have
/// the commission owed to the platform as a negative net.
/// </summary>
public class PayoutItem
{
    public const string UniqueBookingIndexName = "IX_PayoutItems_BookingId";
    public const string AmountsConstraintName = "CK_PayoutItems_ValidAmounts";

    public long Id { get; set; }

    public long PayoutId { get; set; }

    public Payout Payout { get; set; } = null!;

    public long BookingId { get; set; }

    public Booking Booking { get; set; } = null!;

    public int GrossTetri { get; set; }

    public int CommissionTetri { get; set; }

    public int NetTetri { get; set; }

    public DateTime CreatedAtUtc { get; set; } = DateTime.UtcNow;
}
