using Api.Domain;
using Api.Infrastructure;
using Api.Infrastructure.Outbox;
using Microsoft.EntityFrameworkCore;

namespace Api.Modules.Booking;

public sealed class BookingDispatchService(AppDbContext db, IOutboxNudge outboxNudge)
    : IBookingDispatchService
{
    public Task<bool> HasEligibleDriverAsync(
        long vehicleClassId,
        DateOnly travelDate,
        DispatchMode dispatchMode,
        long? directDriverId = null,
        CancellationToken cancellationToken = default) =>
        EligibleDrivers(vehicleClassId, travelDate)
            .AnyAsync(driver => dispatchMode == DispatchMode.Broadcast || driver.Id == directDriverId,
                cancellationToken);

    public async Task<BookingDispatchResult> DispatchAsync(
        long bookingId,
        long? directDriverId = null,
        CancellationToken cancellationToken = default)
    {
        var ownsTransaction = db.Database.CurrentTransaction is null;
        await using var transaction = ownsTransaction
            ? await db.Database.BeginTransactionAsync(cancellationToken)
            : null;

        var booking = await LockBookingAsync(bookingId, cancellationToken);
        if (booking is null)
        {
            return new BookingDispatchResult(BookingDispatchOutcome.BookingNotFound, 0);
        }

        if (booking.Status != BookingStatus.PendingConfirmation)
        {
            return new BookingDispatchResult(BookingDispatchOutcome.NotAwaitingConfirmation, 0);
        }

        var existingOfferCount = await db.BookingDispatchOffers
            .CountAsync(offer => offer.BookingId == booking.Id, cancellationToken);
        if (existingOfferCount > 0)
        {
            return new BookingDispatchResult(BookingDispatchOutcome.AlreadyDispatched, existingOfferCount);
        }

        if (booking.DispatchMode == DispatchMode.Direct && directDriverId is null)
        {
            return new BookingDispatchResult(BookingDispatchOutcome.DirectDriverRequired, 0);
        }

        var eligibleDriverIds = await EligibleDrivers(booking.VehicleClassId, booking.TravelDate)
            .Where(driver => booking.DispatchMode == DispatchMode.Broadcast || driver.Id == directDriverId)
            .OrderBy(driver => driver.Id)
            .Select(driver => driver.Id)
            .ToListAsync(cancellationToken);

        if (eligibleDriverIds.Count == 0)
        {
            return new BookingDispatchResult(BookingDispatchOutcome.NoEligibleDrivers, 0);
        }

        var offers = eligibleDriverIds.Select(driverId => new BookingDispatchOffer
        {
            BookingId = booking.Id,
            DriverId = driverId,
            Status = DispatchOfferStatus.Pending,
            SentAtUtc = DateTime.UtcNow,
        }).ToList();

        db.BookingDispatchOffers.AddRange(offers);
        await db.SaveChangesAsync(cancellationToken);

        foreach (var offer in offers)
        {
            db.OutboxMessages.Add(OutboxMessage.Create(
                OutboxMessageTypes.TelegramDispatchOffer,
                new { offerId = offer.Id }));
        }

        await db.SaveChangesAsync(cancellationToken);
        if (transaction is not null)
        {
            await transaction.CommitAsync(cancellationToken);
            outboxNudge.Nudge();
        }

        return new BookingDispatchResult(BookingDispatchOutcome.Dispatched, offers.Count);
    }

    private IQueryable<Driver> EligibleDrivers(long vehicleClassId, DateOnly travelDate) => db.Drivers
        .Where(driver => driver.Status == DriverStatus.Active)
        .Where(driver => driver.Vehicles.Any(vehicle => vehicle.VehicleClassId == vehicleClassId))
        .Where(driver => !db.DriverAvailabilityBlocks.Any(block =>
            block.DriverId == driver.Id && block.Date == travelDate))
        .Where(driver => !db.Bookings.Any(other =>
            other.DriverId == driver.Id
            && other.TravelDate == travelDate
            && other.Status == BookingStatus.Confirmed));

    private Task<Api.Domain.Booking?> LockBookingAsync(long bookingId, CancellationToken cancellationToken) =>
        db.Bookings
            .FromSqlInterpolated($"""
                SELECT * FROM "Bookings"
                WHERE "Id" = {bookingId}
                FOR UPDATE
                """)
            .SingleOrDefaultAsync(cancellationToken);
}
