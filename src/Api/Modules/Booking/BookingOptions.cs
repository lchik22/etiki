namespace Api.Modules.Booking;

/// <summary>Business constants of the booking lifecycle, overridable per environment.</summary>
public class BookingOptions
{
    public const string SectionName = "Booking";

    /// <summary>
    /// Platform commission percentage applied when the driver has no personal
    /// override; frozen onto each booking at confirmation.
    /// </summary>
    public decimal CommissionDefaultPct { get; set; } = 20m;
}
