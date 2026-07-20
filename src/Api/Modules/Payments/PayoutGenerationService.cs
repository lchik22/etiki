using System.Data;
using Api.Domain;
using Api.Infrastructure;
using Api.Modules.Booking;
using Hangfire;
using Microsoft.EntityFrameworkCore;

namespace Api.Modules.Payments;

public interface IPayoutGenerationService
{
    [DisableConcurrentExecution(timeoutInSeconds: 3_600)]
    Task GeneratePreviousWeekAsync(CancellationToken cancellationToken = default);
}

/// <summary>
/// Copies the just-closed Georgia-local week's realised earnings into the
/// manual settlement ledger. Booking transitions provide the earning instant;
/// the booking keeps the immutable commission and collection snapshots.
/// </summary>
public sealed class PayoutGenerationService(
    AppDbContext db,
    TimeProvider timeProvider,
    ILogger<PayoutGenerationService> logger) : IPayoutGenerationService
{
    public async Task GeneratePreviousWeekAsync(
        CancellationToken cancellationToken = default)
    {
        var (periodFrom, periodTo) = PreviousClosedWeek(timeProvider.GetUtcNow());
        var periodStartUtc = TbilisiTime.ToUtc(periodFrom, TimeOnly.MinValue);
        var periodEndUtc = TbilisiTime.ToUtc(periodTo.AddDays(1), TimeOnly.MinValue);

        await using var transaction = await db.Database.BeginTransactionAsync(
            IsolationLevel.Serializable,
            cancellationToken);
        var earnedRows = await db.BookingStateTransitions
            .AsNoTracking()
            .Where(transition => transition.AtUtc >= periodStartUtc
                && transition.AtUtc < periodEndUtc
                && (transition.ToStatus == BookingStatus.Completed
                    || transition.ToStatus == BookingStatus.CancelledByTraveler))
            .Join(
                db.Bookings.AsNoTracking(),
                transition => transition.BookingId,
                booking => booking.Id,
                (transition, booking) => new
                {
                    Booking = booking,
                    transition.ToStatus,
                    transition.RefundTetri,
                })
            // Terminal state must still agree with the transition that realised
            // the earning. This also excludes malformed historical rows.
            .Where(row => row.Booking.Status == row.ToStatus
                && row.Booking.DriverId != null)
            .OrderBy(row => row.Booking.Id)
            .ToListAsync(cancellationToken);

        var lines = new List<PayoutLine>();
        foreach (var row in earnedRows)
        {
            var grossTetri = row.ToStatus == BookingStatus.Completed
                ? row.Booking.TotalTetri
                : row.Booking.TotalTetri
                    - (row.RefundTetri ?? row.Booking.TotalTetri);
            if (grossTetri <= 0)
            {
                continue;
            }

            var commissionPct = row.Booking.CommissionPct
                ?? throw new InvalidOperationException(
                    $"Booking {row.Booking.Id} has no commission snapshot.");
            var amounts = DriverEarningsCalculator.Calculate(
                grossTetri,
                commissionPct,
                row.Booking.CollectedBy);
            lines.Add(new PayoutLine(
                row.Booking.DriverId!.Value,
                row.Booking.Id,
                amounts.GrossTetri,
                amounts.CommissionTetri,
                amounts.NetTetri));
        }

        var bookingIds = lines.Select(line => line.BookingId).ToList();
        var existingBookingIds = bookingIds.Count == 0
            ? []
            : await db.PayoutItems
                .AsNoTracking()
                .Where(item => bookingIds.Contains(item.BookingId))
                .Select(item => item.BookingId)
                .ToListAsync(cancellationToken);
        var alreadyAssigned = existingBookingIds.ToHashSet();
        var newLines = lines
            .Where(line => !alreadyAssigned.Contains(line.BookingId))
            .ToList();
        var now = timeProvider.GetUtcNow().UtcDateTime;

        foreach (var driverLines in newLines.GroupBy(line => line.DriverId))
        {
            var payout = await db.Payouts.SingleOrDefaultAsync(
                row => row.DriverId == driverLines.Key
                    && row.PeriodFrom == periodFrom
                    && row.PeriodTo == periodTo,
                cancellationToken);
            if (payout?.PaidAtUtc is not null)
            {
                throw new InvalidOperationException(
                    $"Settled payout {payout.Id} cannot accept newly discovered earnings.");
            }

            if (payout is null)
            {
                payout = new Payout
                {
                    DriverId = driverLines.Key,
                    PeriodFrom = periodFrom,
                    PeriodTo = periodTo,
                    // PostgreSQL remains authoritative and re-derives this
                    // value; setting it here also makes the creation audit
                    // describe the completed ledger rather than its empty
                    // pre-item state.
                    TotalTetri = driverLines.Sum(line => line.NetTetri),
                    CreatedAtUtc = now,
                    UpdatedAtUtc = now,
                };
                db.Payouts.Add(payout);
            }

            foreach (var line in driverLines)
            {
                payout.Items.Add(new PayoutItem
                {
                    BookingId = line.BookingId,
                    GrossTetri = line.GrossTetri,
                    CommissionTetri = line.CommissionTetri,
                    NetTetri = line.NetTetri,
                    CreatedAtUtc = now,
                });
            }
        }

        await db.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        logger.LogInformation(
            "Generated {PayoutItemCount} payout items for {PeriodFrom} through {PeriodTo}",
            newLines.Count,
            periodFrom,
            periodTo);
    }

    private static (DateOnly From, DateOnly To) PreviousClosedWeek(DateTimeOffset now)
    {
        var localDate = DateOnly.FromDateTime(
            TimeZoneInfo.ConvertTime(now, TbilisiTime.Zone).DateTime);
        var daysSinceMonday = ((int)localDate.DayOfWeek + 6) % 7;
        var currentMonday = localDate.AddDays(-daysSinceMonday);
        var periodFrom = currentMonday.AddDays(-7);
        return (periodFrom, currentMonday.AddDays(-1));
    }

    private sealed record PayoutLine(
        long DriverId,
        long BookingId,
        int GrossTetri,
        int CommissionTetri,
        int NetTetri);
}
