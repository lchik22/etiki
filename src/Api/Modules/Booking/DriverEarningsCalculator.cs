using Api.Domain;

namespace Api.Modules.Booking;

public sealed record DriverEarningAmounts(
    int GrossTetri,
    int CommissionTetri,
    int NetTetri);

/// <summary>
/// Produces the immutable money line shown to drivers and later copied into
/// payout items. Commission is calculated from the rate frozen on the booking.
/// </summary>
public static class DriverEarningsCalculator
{
    public static DriverEarningAmounts Calculate(
        int grossTetri,
        decimal commissionPct,
        CollectedBy collectedBy)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(grossTetri);
        if (commissionPct is < 0 or > 100)
        {
            throw new ArgumentOutOfRangeException(nameof(commissionPct));
        }

        var commissionTetri = checked((int)decimal.Round(
            grossTetri * commissionPct / 100m,
            decimals: 0,
            MidpointRounding.AwayFromZero));
        var netTetri = collectedBy switch
        {
            CollectedBy.Platform => grossTetri - commissionTetri,
            CollectedBy.Driver => -commissionTetri,
            _ => throw new ArgumentOutOfRangeException(nameof(collectedBy), collectedBy, null),
        };

        return new DriverEarningAmounts(grossTetri, commissionTetri, netTetri);
    }
}
