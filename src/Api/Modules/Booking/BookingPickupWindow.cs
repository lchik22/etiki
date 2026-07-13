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
