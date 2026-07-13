using Api.Domain;
using Microsoft.Extensions.Options;

namespace Api.Modules.Booking;

public enum BookingCancellationCause
{
    Traveler = 1,
    DriverOrSystem = 2,
}

/// <summary>
/// Calculates the cancellation amount from immutable booking facts and an
/// explicit evaluation instant. It performs no I/O and reads no clock, so the
/// same inputs always produce the same whole-tetri result.
/// </summary>
public sealed class BookingRefundCalculator(IOptions<BookingOptions> options)
{
    public int Calculate(
        int totalTetri,
        BookingStatus status,
        DateTime pickupAtUtc,
        DateTime cancelledAtUtc,
        BookingCancellationCause cause)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(totalTetri);

        if (cause == BookingCancellationCause.DriverOrSystem)
        {
            return totalTetri;
        }

        if (cause != BookingCancellationCause.Traveler)
        {
            throw new ArgumentOutOfRangeException(nameof(cause), cause, null);
        }

        if (status == BookingStatus.PendingConfirmation)
        {
            return totalTetri;
        }

        if (status != BookingStatus.Confirmed)
        {
            throw new ArgumentOutOfRangeException(
                nameof(status), status, "Traveler cancellation is not legal from this status.");
        }

        var timeUntilPickup = pickupAtUtc - cancelledAtUtc;
        if (timeUntilPickup >= TimeSpan.FromHours(options.Value.CancellationFullRefundHours))
        {
            return totalTetri;
        }

        if (timeUntilPickup < TimeSpan.FromHours(options.Value.CancellationPartialRefundHours))
        {
            return 0;
        }

        var amount = totalTetri * options.Value.CancellationPartialRefundPct / 100m;
        return checked((int)Math.Round(amount, MidpointRounding.AwayFromZero));
    }
}
