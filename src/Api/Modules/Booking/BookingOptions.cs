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

    /// <summary>Shortest permitted interval between submission and pickup.</summary>
    public int MinLeadTimeHours { get; set; } = 24;

    /// <summary>Furthest permitted pickup instant from submission.</summary>
    public int MaxBookingHorizonDays { get; set; } = 180;

    /// <summary>Minimum notice for a full traveler-cancellation refund.</summary>
    public int CancellationFullRefundHours { get; set; } = 48;

    /// <summary>Minimum notice for the partial traveler-cancellation tier.</summary>
    public int CancellationPartialRefundHours { get; set; } = 24;

    /// <summary>Percentage returned within the partial-refund notice window.</summary>
    public int CancellationPartialRefundPct { get; set; } = 50;

    public int DispatchReminderMinutes { get; set; } = 20;

    public int ConfirmationEscalationMinutes { get; set; } = 40;

    public int ConfirmationExpiryMinutes { get; set; } = 60;

    public int PaymentAbandonMinutes { get; set; } = 60;

    public int TripReminderHours { get; set; } = 24;

    public int AutoCompleteDelayHours { get; set; } = 24;

    public int SweepBatchSize { get; set; } = 100;
}
