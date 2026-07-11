namespace Api.Domain;

/// <summary>
/// A date the driver has blocked out; dispatch never offers bookings on it.
/// Dates are calendar days in the operating timezone (Asia/Tbilisi).
/// </summary>
public class DriverAvailabilityBlock
{
    public long Id { get; set; }

    public long DriverId { get; set; }

    public Driver Driver { get; set; } = null!;

    public DateOnly Date { get; set; }
}
