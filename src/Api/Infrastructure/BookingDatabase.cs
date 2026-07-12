namespace Api.Infrastructure;

/// <summary>
/// Names of database objects the booking code addresses directly — the code
/// sequence it draws from and the constraint it catches violations of.
/// </summary>
public static class BookingDatabase
{
    /// <summary>Feeds the numeric part of public booking codes.</summary>
    public const string PublicCodeSequence = "booking_public_code_seq";

    /// <summary>
    /// Partial unique index enforcing one confirmed booking per driver per
    /// travel date. The confirm path recognizes its violation and answers the
    /// driver with a date conflict instead of an error.
    /// </summary>
    public const string OneConfirmedPerDriverDateIndex = "IX_Bookings_DriverId_TravelDate_Confirmed";
}
