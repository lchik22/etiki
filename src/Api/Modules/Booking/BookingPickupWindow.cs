using Api.Domain;
using Microsoft.Extensions.Options;

namespace Api.Modules.Booking;

public enum PickupWindowResult
{
    Allowed,
    TooSoon,
    TooFar,
}

/// <summary>Evaluates booking bounds against the single derived UTC pickup instant.</summary>
public sealed class BookingPickupWindow(
    IOptions<BookingOptions> options,
    TimeProvider timeProvider)
{
    /// <summary>
    /// Travel dates a traveler may select, in Georgian local time: the date of
    /// the earliest legal pickup through the date of the furthest one. The
    /// earliest date is only partly selectable — pickup times before the lead
    /// time still fail <see cref="Evaluate"/>, which stays authoritative.
    /// </summary>
    public (DateOnly Earliest, DateOnly Latest) SelectableDates()
    {
        var now = timeProvider.GetUtcNow().UtcDateTime;
        var earliest = TimeZoneInfo.ConvertTimeFromUtc(
            now.AddHours(options.Value.MinLeadTimeHours), TbilisiTime.Zone);
        var latest = TimeZoneInfo.ConvertTimeFromUtc(
            now.AddDays(options.Value.MaxBookingHorizonDays), TbilisiTime.Zone);
        return (DateOnly.FromDateTime(earliest), DateOnly.FromDateTime(latest));
    }

    public PickupWindowResult Evaluate(DateOnly travelDate, TimeOnly pickupTime)
    {
        if (travelDate == default)
        {
            return PickupWindowResult.TooSoon;
        }

        var pickupAtUtc = TbilisiTime.ToUtc(travelDate, pickupTime);
        var now = timeProvider.GetUtcNow().UtcDateTime;

        if (pickupAtUtc < now.AddHours(options.Value.MinLeadTimeHours))
        {
            return PickupWindowResult.TooSoon;
        }

        return pickupAtUtc > now.AddDays(options.Value.MaxBookingHorizonDays)
            ? PickupWindowResult.TooFar
            : PickupWindowResult.Allowed;
    }
}
