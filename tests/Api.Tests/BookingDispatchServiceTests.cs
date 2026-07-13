using System.Text.Json;
using Api.Domain;
using Api.Infrastructure;
using Api.Modules.Booking;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using BookingEntity = Api.Domain.Booking;

namespace Api.Tests;

[Collection(PostgresCollection.Name)]
public class BookingDispatchServiceTests(PostgresApiFactory factory)
{
    private static readonly DateOnly TravelDate = new(2026, 10, 12);

    private async Task<T> WithDbAsync<T>(Func<AppDbContext, Task<T>> action)
    {
        using var scope = factory.Services.CreateScope();
        return await action(scope.ServiceProvider.GetRequiredService<AppDbContext>());
    }

    private async Task<T> WithServiceAsync<T>(Func<IBookingDispatchService, Task<T>> action)
    {
        using var scope = factory.Services.CreateScope();
        return await action(scope.ServiceProvider.GetRequiredService<IBookingDispatchService>());
    }

    private async Task<T> WithMachineAsync<T>(Func<IBookingStateMachine, Task<T>> action)
    {
        using var scope = factory.Services.CreateScope();
        return await action(scope.ServiceProvider.GetRequiredService<IBookingStateMachine>());
    }

    private Task<long> SeedRouteAsync() => WithDbAsync(async db =>
    {
        var suffix = Guid.NewGuid().ToString("n");
        var place = new Place { Slug = $"dispatch-place-{suffix}", NameEn = "Test Place", Region = "Test" };
        db.Places.Add(place);
        await db.SaveChangesAsync();

        var route = new RouteProduct
        {
            Slug = $"dispatch-route-{suffix}",
            TitleEn = "Test Route",
            SummaryEn = "A synthetic route for dispatch tests.",
            Type = RouteType.DayTrip,
            DurationHours = 8,
            DeparturePlaceId = place.Id,
            Published = true,
        };
        db.RouteProducts.Add(route);
        await db.SaveChangesAsync();
        return route.Id;
    });

    private Task<long> CreateDriverAsync(
        long vehicleClassId = 1,
        DriverStatus status = DriverStatus.Active,
        bool withVehicle = true) => WithDbAsync(async db =>
    {
        var driver = new Driver
        {
            DisplayName = $"Driver {Guid.NewGuid():n}"[..20],
            Photo = status == DriverStatus.Active ? "drivers/dispatch-test.webp" : null,
            Status = status,
        };
        db.Drivers.Add(driver);
        await db.SaveChangesAsync();

        if (withVehicle)
        {
            db.Vehicles.Add(new Vehicle
            {
                DriverId = driver.Id,
                VehicleClassId = vehicleClassId,
                Make = "Test",
                Model = "Vehicle",
                Year = 2025,
                Plate = $"TEST{driver.Id}",
                Seats = 4,
            });
            await db.SaveChangesAsync();
        }

        return driver.Id;
    });

    private static BookingEntity NewBooking(long routeId, DispatchMode mode) => new()
    {
        RouteProductId = routeId,
        VehicleClassId = 1,
        TravelDate = TravelDate,
        PickupTime = new TimeOnly(9, 0),
        PickupText = "Test pickup",
        Pax = 2,
        ContactName = "Test Traveler",
        ContactEmail = "traveler@example.test",
        ContactPhone = "+995 000 000 000",
        Status = BookingStatus.PendingConfirmation,
        Source = BookingSource.Web,
        PaymentMethod = PaymentMethod.Online,
        DispatchMode = mode,
        PriceSnapshotJson = """{"totalTetri":25000}""",
        TotalTetri = 25000,
    };

    private Task<long> CreateBookingAsync(long routeId, DispatchMode mode) => WithMachineAsync(async machine =>
        (await machine.CreateAsync(NewBooking(routeId, mode), BookingActor.Traveler)).Id);

    [Fact]
    public async Task Dispatch_ShouldCreateOneOfferAndIdOnlySend_WhenDirectDriverIsEligible()
    {
        var routeId = await SeedRouteAsync();
        var driverId = await CreateDriverAsync();
        var bookingId = await CreateBookingAsync(routeId, DispatchMode.Direct);

        var result = await WithServiceAsync(service => service.DispatchAsync(bookingId, driverId));

        result.Should().Be(new BookingDispatchResult(BookingDispatchOutcome.Dispatched, 1));
        await WithDbAsync(async db =>
        {
            var offer = await db.BookingDispatchOffers.SingleAsync(row => row.BookingId == bookingId);
            offer.DriverId.Should().Be(driverId);
            offer.Status.Should().Be(DispatchOfferStatus.Pending);

            var message = await db.OutboxMessages.SingleAsync(row =>
                row.Type == OutboxMessageTypes.TelegramDispatchOffer
                && EF.Functions.JsonContains(row.PayloadJson, $$"""{"offerId":{{offer.Id}}}"""));
            using var payload = JsonDocument.Parse(message.PayloadJson);
            payload.RootElement.EnumerateObject().Select(property => property.Name)
                .Should().ContainSingle().Which.Should().Be(
                    "offerId", "dispatch payloads carry no traveler or driver details");
            return 0;
        });
    }

    [Fact]
    public async Task Dispatch_ShouldOfferOnlyToEligibleDrivers_WhenBroadcast()
    {
        await WithDbAsync(async db =>
        {
            await db.Drivers.ExecuteUpdateAsync(update =>
                update.SetProperty(driver => driver.Status, DriverStatus.Suspended));
            return 0;
        });
        var routeId = await SeedRouteAsync();
        var eligible = await CreateDriverAsync();
        var inactive = await CreateDriverAsync(status: DriverStatus.Suspended);
        var wrongClass = await CreateDriverAsync(vehicleClassId: 2);
        var noVehicle = await CreateDriverAsync(withVehicle: false);
        var blocked = await CreateDriverAsync();
        var busy = await CreateDriverAsync();

        await WithDbAsync(async db =>
        {
            db.DriverAvailabilityBlocks.Add(new DriverAvailabilityBlock { DriverId = blocked, Date = TravelDate });
            await db.SaveChangesAsync();
            return 0;
        });

        var busyBooking = await CreateBookingAsync(routeId, DispatchMode.Direct);
        var busyOffer = await WithDbAsync(async db =>
        {
            var offer = new BookingDispatchOffer { BookingId = busyBooking, DriverId = busy };
            db.BookingDispatchOffers.Add(offer);
            await db.SaveChangesAsync();
            return offer.Id;
        });
        (await WithMachineAsync(machine => machine.ConfirmOfferAsync(busyOffer)))
            .Should().Be(OfferActionResult.Confirmed);

        var bookingId = await CreateBookingAsync(routeId, DispatchMode.Broadcast);
        var result = await WithServiceAsync(service => service.DispatchAsync(bookingId));

        result.Should().Be(new BookingDispatchResult(BookingDispatchOutcome.Dispatched, 1));
        var offeredDrivers = await WithDbAsync(db => db.BookingDispatchOffers
            .Where(offer => offer.BookingId == bookingId)
            .Select(offer => offer.DriverId)
            .ToListAsync());
        offeredDrivers.Should().Equal(eligible);
        offeredDrivers.Should().NotIntersectWith(new[] { inactive, wrongClass, noVehicle, blocked, busy });
    }

    [Fact]
    public async Task Dispatch_ShouldBeIdempotent_WhenBookingAlreadyHasOffers()
    {
        var routeId = await SeedRouteAsync();
        var driverId = await CreateDriverAsync();
        var bookingId = await CreateBookingAsync(routeId, DispatchMode.Direct);

        var first = await WithServiceAsync(service => service.DispatchAsync(bookingId, driverId));
        var second = await WithServiceAsync(service => service.DispatchAsync(bookingId, driverId));

        first.Outcome.Should().Be(BookingDispatchOutcome.Dispatched);
        second.Should().Be(new BookingDispatchResult(BookingDispatchOutcome.AlreadyDispatched, 1));
        await WithDbAsync(async db =>
        {
            (await db.BookingDispatchOffers.CountAsync(offer => offer.BookingId == bookingId)).Should().Be(1);
            return 0;
        });
    }

    [Fact]
    public async Task Dispatch_ShouldJoinOuterTransaction_WhenSubmissionOwnsCommit()
    {
        var routeId = await SeedRouteAsync();
        var driverId = await CreateDriverAsync();
        var bookingId = await CreateBookingAsync(routeId, DispatchMode.Direct);
        var sendCountBefore = await WithDbAsync(db => db.OutboxMessages.CountAsync(message =>
            message.Type == OutboxMessageTypes.TelegramDispatchOffer));

        using (var scope = factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            var service = scope.ServiceProvider.GetRequiredService<IBookingDispatchService>();
            await using var transaction = await db.Database.BeginTransactionAsync();

            (await service.DispatchAsync(bookingId, driverId)).Outcome
                .Should().Be(BookingDispatchOutcome.Dispatched);
            await transaction.RollbackAsync();
        }

        await WithDbAsync(async db =>
        {
            (await db.BookingDispatchOffers.AnyAsync(offer => offer.BookingId == bookingId)).Should().BeFalse();
            (await db.OutboxMessages.CountAsync(message =>
                message.Type == OutboxMessageTypes.TelegramDispatchOffer)).Should().Be(sendCountBefore);
            return 0;
        });
    }

    [Fact]
    public async Task Dispatch_ShouldRequireSelectedDriver_WhenModeIsDirect()
    {
        var routeId = await SeedRouteAsync();
        var bookingId = await CreateBookingAsync(routeId, DispatchMode.Direct);

        var result = await WithServiceAsync(service => service.DispatchAsync(bookingId));

        result.Should().Be(new BookingDispatchResult(BookingDispatchOutcome.DirectDriverRequired, 0));
    }

    [Fact]
    public async Task Dispatch_ShouldReturnNoEligibleDrivers_WhenSelectedDriverIsBlocked()
    {
        var routeId = await SeedRouteAsync();
        var driverId = await CreateDriverAsync();
        var bookingId = await CreateBookingAsync(routeId, DispatchMode.Direct);
        await WithDbAsync(async db =>
        {
            db.DriverAvailabilityBlocks.Add(new DriverAvailabilityBlock { DriverId = driverId, Date = TravelDate });
            await db.SaveChangesAsync();
            return 0;
        });

        var result = await WithServiceAsync(service => service.DispatchAsync(bookingId, driverId));

        result.Should().Be(new BookingDispatchResult(BookingDispatchOutcome.NoEligibleDrivers, 0));
        await WithDbAsync(async db =>
        {
            (await db.BookingDispatchOffers.AnyAsync(offer => offer.BookingId == bookingId)).Should().BeFalse();
            return 0;
        });
    }
}
