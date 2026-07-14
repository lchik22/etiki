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
public class BookingStateMachineTests(PostgresApiFactory factory)
{
    private static readonly DateOnly TravelDate = new(2026, 9, 10);

    private static string UniqueSlug(string prefix) => $"{prefix}-{Guid.NewGuid():n}";

    private async Task<T> WithDbAsync<T>(Func<AppDbContext, Task<T>> action)
    {
        using var scope = factory.Services.CreateScope();
        return await action(scope.ServiceProvider.GetRequiredService<AppDbContext>());
    }

    private async Task<T> WithMachineAsync<T>(Func<IBookingStateMachine, Task<T>> action)
    {
        using var scope = factory.Services.CreateScope();
        return await action(scope.ServiceProvider.GetRequiredService<IBookingStateMachine>());
    }

    private Task<long> SeedRouteAsync() => WithDbAsync(async db =>
    {
        var place = new Place { Slug = UniqueSlug("sm-place"), NameEn = "Test Place", Region = "Test" };
        db.Places.Add(place);
        await db.SaveChangesAsync();
        var route = new RouteProduct
        {
            Slug = UniqueSlug("sm-route"),
            TitleEn = "Test Route",
            SummaryEn = "A synthetic route for state machine tests.",
            Type = RouteType.DayTrip,
            DurationHours = 8,
            DeparturePlaceId = place.Id,
            Published = true,
        };
        db.RouteProducts.Add(route);
        await db.SaveChangesAsync();
        return route.Id;
    });

    private Task<long> CreateDriverAsync(decimal? commissionOverride = null, DriverStatus status = DriverStatus.Active)
        => WithDbAsync(async db =>
        {
            var driver = new Driver
            {
                DisplayName = $"Driver {Guid.NewGuid():n}"[..20],
                Photo = status == DriverStatus.Active ? "drivers/state-machine-test.webp" : null,
                Status = status,
                CommissionPctOverride = commissionOverride,
            };
            db.Drivers.Add(driver);
            await db.SaveChangesAsync();
            return driver.Id;
        });

    private static BookingEntity NewBooking(
        long routeId,
        DispatchMode mode = DispatchMode.Broadcast,
        BookingStatus status = BookingStatus.PendingConfirmation,
        DateOnly? travelDate = null,
        PaymentMethod paymentMethod = PaymentMethod.Online) => new()
    {
        RouteProductId = routeId,
        VehicleClassId = 1,
        TravelDate = travelDate ?? TravelDate,
        PickupTime = new TimeOnly(9, 0),
        PickupText = "Test hotel lobby",
        Pax = 2,
        ContactName = "Test Traveler",
        ContactEmail = "traveler@example.test",
        ContactPhone = "+995 000 000 000",
        Status = status,
        Source = BookingSource.Web,
        PaymentMethod = paymentMethod,
        DispatchMode = mode,
        PriceSnapshotJson = """{"totalTetri": 25000}""",
        TotalTetri = 25000,
    };

    private Task<long> CreateBookingAsync(
        long routeId,
        DispatchMode mode = DispatchMode.Broadcast,
        BookingStatus status = BookingStatus.PendingConfirmation,
        DateOnly? travelDate = null)
        => WithMachineAsync(async machine =>
            (await machine.CreateAsync(NewBooking(routeId, mode, status, travelDate), BookingActor.Traveler)).Id);

    private Task<long> AddOfferAsync(long bookingId, long driverId) => WithDbAsync(async db =>
    {
        var offer = new BookingDispatchOffer { BookingId = bookingId, DriverId = driverId };
        db.BookingDispatchOffers.Add(offer);
        await db.SaveChangesAsync();
        return offer.Id;
    });

    private Task<BookingEntity> GetBookingAsync(long id)
        => WithDbAsync(db => db.Bookings.SingleAsync(b => b.Id == id));

    private Task<BookingDispatchOffer> GetOfferAsync(long id)
        => WithDbAsync(db => db.BookingDispatchOffers.SingleAsync(o => o.Id == id));

    private Task<List<BookingStateTransition>> GetTransitionsAsync(long bookingId)
        => WithDbAsync(db => db.BookingStateTransitions
            .Where(t => t.BookingId == bookingId)
            .OrderBy(t => t.Id)
            .ToListAsync());

    /// <summary>Outbox rows of a type whose payload carries the given identifier.</summary>
    private Task<List<OutboxMessage>> GetOutboxAsync(string type, string idProperty, long idValue)
        => WithDbAsync(async db =>
        {
            var rows = await db.OutboxMessages.Where(m => m.Type == type).ToListAsync();
            return rows
                .Where(m =>
                {
                    using var payload = JsonDocument.Parse(m.PayloadJson);
                    return payload.RootElement.TryGetProperty(idProperty, out var value)
                        && value.GetInt64() == idValue;
                })
                .ToList();
        });

    // --- Creation ---

    [Fact]
    public async Task Create_ShouldAssignCodeComputePickupAndRecordHistory()
    {
        var routeId = await SeedRouteAsync();

        var bookingId = await CreateBookingAsync(routeId);

        var booking = await GetBookingAsync(bookingId);
        booking.PublicCode.Should().MatchRegex(@"^GT-\d{4}-\d{6}$");
        booking.Status.Should().Be(BookingStatus.PendingConfirmation);
        // 09:00 in Georgia (UTC+4) is 05:00 UTC.
        booking.PickupAtUtc.Should().Be(TravelDate.ToDateTime(new TimeOnly(5, 0), DateTimeKind.Utc));
        booking.CollectedBy.Should().Be(CollectedBy.Platform);
        booking.StatusChangedAtUtc.Should().BeCloseTo(DateTime.UtcNow, TimeSpan.FromMinutes(1));

        var transitions = await GetTransitionsAsync(bookingId);
        transitions.Should().ContainSingle();
        transitions[0].FromStatus.Should().BeNull();
        transitions[0].ToStatus.Should().Be(BookingStatus.PendingConfirmation);
        transitions[0].ActorType.Should().Be(BookingActorType.Traveler);

        (await GetOutboxAsync(OutboxMessageTypes.EmailBookingReceived, "bookingId", bookingId))
            .Should().ContainSingle();
    }

    [Fact]
    public async Task Create_ShouldAssignDistinctCodes_ForSequentialBookings()
    {
        var routeId = await SeedRouteAsync();

        var first = await GetBookingAsync(await CreateBookingAsync(routeId));
        var second = await GetBookingAsync(await CreateBookingAsync(routeId));

        second.PublicCode.Should().NotBe(first.PublicCode);
    }

    [Fact]
    public async Task Create_ShouldDeriveDriverCollection_WhenPaymentIsOffline()
    {
        var routeId = await SeedRouteAsync();

        var bookingId = await WithMachineAsync(async machine =>
            (await machine.CreateAsync(
                NewBooking(routeId, paymentMethod: PaymentMethod.Offline),
                BookingActor.ForAdmin(1))).Id);

        (await GetBookingAsync(bookingId)).CollectedBy.Should().Be(CollectedBy.Driver);
    }

    [Fact]
    public async Task Create_ShouldThrow_WhenInitialStatusIsNotAnEntryState()
    {
        var routeId = await SeedRouteAsync();

        var act = () => WithMachineAsync(machine =>
            machine.CreateAsync(NewBooking(routeId, status: BookingStatus.Confirmed), BookingActor.Traveler));

        await act.Should().ThrowAsync<BookingTransitionException>();
    }

    // --- Confirm ---

    [Fact]
    public async Task Confirm_ShouldConfirmBookingAndSupersedeOtherOffers()
    {
        var routeId = await SeedRouteAsync();
        var winnerDriver = await CreateDriverAsync();
        var loserDriver = await CreateDriverAsync();
        var bookingId = await CreateBookingAsync(routeId);
        var winnerOffer = await AddOfferAsync(bookingId, winnerDriver);
        var loserOffer = await AddOfferAsync(bookingId, loserDriver);

        var result = await WithMachineAsync(m => m.ConfirmOfferAsync(winnerOffer));

        result.Should().Be(OfferActionResult.Confirmed);
        var booking = await GetBookingAsync(bookingId);
        booking.Status.Should().Be(BookingStatus.Confirmed);
        booking.DriverId.Should().Be(winnerDriver);
        booking.CommissionPct.Should().Be(20m);
        (await GetOfferAsync(winnerOffer)).Status.Should().Be(DispatchOfferStatus.Confirmed);
        (await GetOfferAsync(loserOffer)).Status.Should().Be(DispatchOfferStatus.Superseded);

        var transitions = await GetTransitionsAsync(bookingId);
        transitions.Should().HaveCount(2);
        transitions[1].FromStatus.Should().Be(BookingStatus.PendingConfirmation);
        transitions[1].ToStatus.Should().Be(BookingStatus.Confirmed);
        transitions[1].ActorType.Should().Be(BookingActorType.Driver);
        transitions[1].ActorId.Should().Be(winnerDriver);

        (await GetOutboxAsync(OutboxMessageTypes.EmailBookingConfirmed, "bookingId", bookingId))
            .Should().ContainSingle();
        (await GetOutboxAsync(OutboxMessageTypes.TelegramOfferStatusChanged, "offerId", loserOffer))
            .Should().ContainSingle();
    }

    [Fact]
    public async Task Confirm_ShouldSnapshotOverriddenCommission_WhenDriverHasOverride()
    {
        var routeId = await SeedRouteAsync();
        var driverId = await CreateDriverAsync(commissionOverride: 15m);
        var bookingId = await CreateBookingAsync(routeId);
        var offerId = await AddOfferAsync(bookingId, driverId);

        await WithMachineAsync(m => m.ConfirmOfferAsync(offerId));

        (await GetBookingAsync(bookingId)).CommissionPct.Should().Be(15m);
    }

    [Fact]
    public async Task Confirm_ShouldAnswerIdempotently_WhenSameDriverConfirmsTwice()
    {
        var routeId = await SeedRouteAsync();
        var driverId = await CreateDriverAsync();
        var bookingId = await CreateBookingAsync(routeId);
        var offerId = await AddOfferAsync(bookingId, driverId);

        await WithMachineAsync(m => m.ConfirmOfferAsync(offerId));
        var duplicate = await WithMachineAsync(m => m.ConfirmOfferAsync(offerId));

        duplicate.Should().Be(OfferActionResult.AlreadyResponded);
        (await GetTransitionsAsync(bookingId)).Should().HaveCount(2, "a duplicate never causes a state change");
    }

    [Fact]
    public async Task Confirm_ShouldReturnAlreadyTaken_WhenAnotherDriverConfirmedFirst()
    {
        var routeId = await SeedRouteAsync();
        var winnerDriver = await CreateDriverAsync();
        var loserDriver = await CreateDriverAsync();
        var bookingId = await CreateBookingAsync(routeId);
        var winnerOffer = await AddOfferAsync(bookingId, winnerDriver);
        var loserOffer = await AddOfferAsync(bookingId, loserDriver);
        await WithMachineAsync(m => m.ConfirmOfferAsync(winnerOffer));

        var result = await WithMachineAsync(m => m.ConfirmOfferAsync(loserOffer));

        result.Should().Be(OfferActionResult.AlreadyTaken);
        (await GetBookingAsync(bookingId)).DriverId.Should().Be(winnerDriver);
    }

    [Fact]
    public async Task Confirm_ShouldRejectSecondDriver_WhenConfirmsRaceOnOneBooking()
    {
        var routeId = await SeedRouteAsync();
        var driverA = await CreateDriverAsync();
        var driverB = await CreateDriverAsync();
        var bookingId = await CreateBookingAsync(routeId);
        var offerA = await AddOfferAsync(bookingId, driverA);
        var offerB = await AddOfferAsync(bookingId, driverB);

        var results = await Task.WhenAll(
            Task.Run(() => WithMachineAsync(m => m.ConfirmOfferAsync(offerA))),
            Task.Run(() => WithMachineAsync(m => m.ConfirmOfferAsync(offerB))));

        results.Should().ContainSingle(r => r == OfferActionResult.Confirmed);
        results.Should().ContainSingle(r => r == OfferActionResult.AlreadyTaken);

        var booking = await GetBookingAsync(bookingId);
        booking.Status.Should().Be(BookingStatus.Confirmed);
        var offers = new[] { await GetOfferAsync(offerA), await GetOfferAsync(offerB) };
        offers.Should().ContainSingle(o => o.Status == DispatchOfferStatus.Confirmed);
        offers.Should().ContainSingle(o => o.Status == DispatchOfferStatus.Superseded);
        offers.Single(o => o.Status == DispatchOfferStatus.Confirmed).DriverId.Should().Be(booking.DriverId);
        (await GetTransitionsAsync(bookingId)).Should().HaveCount(2, "only one confirm may transition the booking");
    }

    [Fact]
    public async Task Confirm_ShouldDeclineWithDateConflict_WhenDriverAlreadyConfirmedThatDate()
    {
        var routeId = await SeedRouteAsync();
        var driverId = await CreateDriverAsync();
        var firstBooking = await CreateBookingAsync(routeId, DispatchMode.Direct);
        var firstOffer = await AddOfferAsync(firstBooking, driverId);
        await WithMachineAsync(m => m.ConfirmOfferAsync(firstOffer));
        // The second same-date offer reaches the driver after their first win,
        // the window the uniqueness index exists to close.
        var secondBooking = await CreateBookingAsync(routeId, DispatchMode.Direct);
        var secondOffer = await AddOfferAsync(secondBooking, driverId);

        var result = await WithMachineAsync(m => m.ConfirmOfferAsync(secondOffer));

        result.Should().Be(OfferActionResult.DateConflict);
        var offer = await GetOfferAsync(secondOffer);
        offer.Status.Should().Be(DispatchOfferStatus.Declined);
        offer.DeclineReason.Should().Be(OfferDeclineReasons.DateConflict);
        var booking = await GetBookingAsync(secondBooking);
        booking.Status.Should().Be(BookingStatus.Declined, "direct dispatch dies with its only driver");
        booking.DriverId.Should().BeNull();
        (await GetOutboxAsync(OutboxMessageTypes.EmailBookingDeclined, "bookingId", secondBooking))
            .Should().ContainSingle();
    }

    [Fact]
    public async Task Confirm_ShouldExpireBroadcastBooking_WhenDateConflictClosesLastOpenOffer()
    {
        var routeId = await SeedRouteAsync();
        var driverId = await CreateDriverAsync();
        var firstBooking = await CreateBookingAsync(routeId, DispatchMode.Direct);
        await WithMachineAsync(m => m.ConfirmOfferAsync(AddOfferAsync(firstBooking, driverId).Result));
        var secondBooking = await CreateBookingAsync(routeId, DispatchMode.Broadcast);
        var secondOffer = await AddOfferAsync(secondBooking, driverId);

        var result = await WithMachineAsync(m => m.ConfirmOfferAsync(secondOffer));

        result.Should().Be(OfferActionResult.DateConflict);
        var booking = await GetBookingAsync(secondBooking);
        booking.Status.Should().Be(BookingStatus.Expired);
        (await GetTransitionsAsync(secondBooking)).Last().Note.Should().Be(BookingTransitionNotes.AllDeclined);
    }

    [Fact]
    public async Task Confirm_ShouldKeepBroadcastBookingOpen_WhenDateConflictLeavesOtherOffers()
    {
        var routeId = await SeedRouteAsync();
        var busyDriver = await CreateDriverAsync();
        var freeDriver = await CreateDriverAsync();
        var firstBooking = await CreateBookingAsync(routeId, DispatchMode.Direct);
        await WithMachineAsync(m => m.ConfirmOfferAsync(AddOfferAsync(firstBooking, busyDriver).Result));
        var secondBooking = await CreateBookingAsync(routeId, DispatchMode.Broadcast);
        var busyOffer = await AddOfferAsync(secondBooking, busyDriver);
        var freeOffer = await AddOfferAsync(secondBooking, freeDriver);

        var result = await WithMachineAsync(m => m.ConfirmOfferAsync(busyOffer));

        result.Should().Be(OfferActionResult.DateConflict);
        (await GetBookingAsync(secondBooking)).Status.Should().Be(BookingStatus.PendingConfirmation);
        (await GetOfferAsync(freeOffer)).Status.Should().Be(DispatchOfferStatus.Pending);
    }

    [Fact]
    public async Task Confirm_ShouldAllowExactlyOneBooking_WhenSameDriverRacesAcrossSameDateBookings()
    {
        var routeId = await SeedRouteAsync();
        var driverId = await CreateDriverAsync();
        var bookingA = await CreateBookingAsync(routeId, DispatchMode.Direct);
        var bookingB = await CreateBookingAsync(routeId, DispatchMode.Direct);
        var offerA = await AddOfferAsync(bookingA, driverId);
        var offerB = await AddOfferAsync(bookingB, driverId);

        var results = await Task.WhenAll(
            Task.Run(() => WithMachineAsync(m => m.ConfirmOfferAsync(offerA))),
            Task.Run(() => WithMachineAsync(m => m.ConfirmOfferAsync(offerB))));

        // The uniqueness index guarantees a single winner; if the winner's
        // transaction withdraws the other card first, the losing confirmation
        // still folds that withdrawal into the same date-conflict semantics.
        results.Should().ContainSingle(r => r == OfferActionResult.Confirmed);
        results.Should().ContainSingle(r => r == OfferActionResult.DateConflict);

        var bookings = new[] { await GetBookingAsync(bookingA), await GetBookingAsync(bookingB) };
        bookings.Should().ContainSingle(b => b.Status == BookingStatus.Confirmed);
        bookings.Should().ContainSingle(b => b.Status == BookingStatus.Declined);
        var offers = new[] { await GetOfferAsync(offerA), await GetOfferAsync(offerB) };
        offers.Should().ContainSingle(offer => offer.Status == DispatchOfferStatus.Confirmed);
        offers.Should().ContainSingle(offer =>
            offer.Status == DispatchOfferStatus.Declined
            && offer.DeclineReason == OfferDeclineReasons.DateConflict);
        var confirmedCount = await WithDbAsync(db => db.Bookings.CountAsync(
            b => b.DriverId == driverId && b.TravelDate == TravelDate && b.Status == BookingStatus.Confirmed));
        confirmedCount.Should().Be(1, "one confirmed booking per driver per date is database-enforced");
    }

    [Fact]
    public async Task Confirm_ShouldSupersedeWinnersSameDateOffersOnOtherBookings()
    {
        var routeId = await SeedRouteAsync();
        var winnerDriver = await CreateDriverAsync();
        var otherDriver = await CreateDriverAsync();
        var bookingA = await CreateBookingAsync(routeId);
        var bookingB = await CreateBookingAsync(routeId);
        var offerOnA = await AddOfferAsync(bookingA, winnerDriver);
        var crossOffer = await AddOfferAsync(bookingB, winnerDriver);
        var survivingOffer = await AddOfferAsync(bookingB, otherDriver);

        await WithMachineAsync(m => m.ConfirmOfferAsync(offerOnA));

        (await GetOfferAsync(crossOffer)).Status.Should().Be(DispatchOfferStatus.Superseded);
        (await GetOfferAsync(survivingOffer)).Status.Should().Be(DispatchOfferStatus.Pending);
        (await GetBookingAsync(bookingB)).Status.Should().Be(BookingStatus.PendingConfirmation);
        (await GetOutboxAsync(OutboxMessageTypes.OpsAlert, "offerId", crossOffer)).Should().ContainSingle();
    }

    [Fact]
    public async Task Confirm_ShouldNotTouchSameDriverOffers_OnOtherTravelDates()
    {
        var routeId = await SeedRouteAsync();
        var driverId = await CreateDriverAsync();
        var bookingA = await CreateBookingAsync(routeId);
        var otherDateBooking = await CreateBookingAsync(routeId, travelDate: TravelDate.AddDays(1));
        var offerOnA = await AddOfferAsync(bookingA, driverId);
        var otherDateOffer = await AddOfferAsync(otherDateBooking, driverId);

        await WithMachineAsync(m => m.ConfirmOfferAsync(offerOnA));

        (await GetOfferAsync(otherDateOffer)).Status.Should().Be(DispatchOfferStatus.Pending);
    }

    // --- Decline ---

    [Fact]
    public async Task Decline_ShouldDeclineBooking_WhenDirectDispatch()
    {
        var routeId = await SeedRouteAsync();
        var driverId = await CreateDriverAsync();
        var bookingId = await CreateBookingAsync(routeId, DispatchMode.Direct);
        var offerId = await AddOfferAsync(bookingId, driverId);

        var result = await WithMachineAsync(m => m.DeclineOfferAsync(offerId));

        result.Should().Be(OfferActionResult.Declined);
        (await GetOfferAsync(offerId)).Status.Should().Be(DispatchOfferStatus.Declined);
        var booking = await GetBookingAsync(bookingId);
        booking.Status.Should().Be(BookingStatus.Declined);
        var transitions = await GetTransitionsAsync(bookingId);
        transitions.Last().ActorType.Should().Be(BookingActorType.Driver);
        transitions.Last().ActorId.Should().Be(driverId);
        (await GetOutboxAsync(OutboxMessageTypes.EmailBookingDeclined, "bookingId", bookingId))
            .Should().ContainSingle();
        (await GetOutboxAsync(OutboxMessageTypes.OpsAlert, "bookingId", bookingId)).Should().NotBeEmpty();
    }

    [Fact]
    public async Task Decline_ShouldKeepBroadcastBookingOpen_WhileOffersRemain()
    {
        var routeId = await SeedRouteAsync();
        var decliningDriver = await CreateDriverAsync();
        var otherDriver = await CreateDriverAsync();
        var bookingId = await CreateBookingAsync(routeId);
        var decliningOffer = await AddOfferAsync(bookingId, decliningDriver);
        await AddOfferAsync(bookingId, otherDriver);

        var result = await WithMachineAsync(m => m.DeclineOfferAsync(decliningOffer));

        result.Should().Be(OfferActionResult.Declined);
        (await GetBookingAsync(bookingId)).Status.Should().Be(BookingStatus.PendingConfirmation);
    }

    [Fact]
    public async Task Decline_ShouldExpireBroadcastBooking_WhenAllOffersDeclined()
    {
        var routeId = await SeedRouteAsync();
        var driverA = await CreateDriverAsync();
        var driverB = await CreateDriverAsync();
        var bookingId = await CreateBookingAsync(routeId);
        var offerA = await AddOfferAsync(bookingId, driverA);
        var offerB = await AddOfferAsync(bookingId, driverB);

        await WithMachineAsync(m => m.DeclineOfferAsync(offerA));
        var lastResult = await WithMachineAsync(m => m.DeclineOfferAsync(offerB));

        lastResult.Should().Be(OfferActionResult.Declined);
        var booking = await GetBookingAsync(bookingId);
        booking.Status.Should().Be(BookingStatus.Expired);
        (await GetTransitionsAsync(bookingId)).Last().Note.Should().Be(BookingTransitionNotes.AllDeclined);
        (await GetOutboxAsync(OutboxMessageTypes.EmailBookingExpired, "bookingId", bookingId))
            .Should().ContainSingle();
    }

    [Fact]
    public async Task Decline_ShouldAnswerIdempotently_WhenDeclinedTwice()
    {
        var routeId = await SeedRouteAsync();
        var driverId = await CreateDriverAsync();
        var bookingId = await CreateBookingAsync(routeId, DispatchMode.Direct);
        var offerId = await AddOfferAsync(bookingId, driverId);

        await WithMachineAsync(m => m.DeclineOfferAsync(offerId));
        var duplicate = await WithMachineAsync(m => m.DeclineOfferAsync(offerId));

        duplicate.Should().Be(OfferActionResult.AlreadyResponded);
        (await GetTransitionsAsync(bookingId)).Should().HaveCount(2);
    }

    // --- Cancellation ---

    [Fact]
    public async Task CancelByTraveler_ShouldCancelAndCloseOffers_WhenAwaitingConfirmation()
    {
        var routeId = await SeedRouteAsync();
        var driverId = await CreateDriverAsync();
        var bookingId = await CreateBookingAsync(routeId);
        var offerId = await AddOfferAsync(bookingId, driverId);

        var outcome = await WithMachineAsync(m =>
            m.CancelByTravelerAsync(bookingId, BookingActor.Traveler));

        outcome.Outcome.Should().Be(BookingCancelOutcome.Cancelled);
        outcome.RefundTetri.Should().Be(25_000, "pre-confirmation cancellation is always full");
        (await GetBookingAsync(bookingId)).Status.Should().Be(BookingStatus.CancelledByTraveler);
        (await GetOfferAsync(offerId)).Status.Should().Be(DispatchOfferStatus.Expired);
        (await GetOutboxAsync(OutboxMessageTypes.EmailBookingCancelledByTraveler, "bookingId", bookingId))
            .Should().ContainSingle();
    }

    [Fact]
    public async Task CancelByTraveler_ShouldCancelConfirmedBooking_AndKeepWinnerOfferHistory()
    {
        var routeId = await SeedRouteAsync();
        var driverId = await CreateDriverAsync();
        var bookingId = await CreateBookingAsync(
            routeId,
            travelDate: DateOnly.FromDateTime(DateTime.UtcNow.AddDays(7)));
        var offerId = await AddOfferAsync(bookingId, driverId);
        await WithMachineAsync(m => m.ConfirmOfferAsync(offerId));

        var outcome = await WithMachineAsync(m =>
            m.CancelByTravelerAsync(bookingId, BookingActor.Traveler));

        outcome.Outcome.Should().Be(BookingCancelOutcome.Cancelled);
        outcome.RefundTetri.Should().Be(25_000);
        var cancelledBooking = await GetBookingAsync(bookingId);
        cancelledBooking.Status.Should().Be(BookingStatus.CancelledByTraveler);
        var cancellationTransition = (await GetTransitionsAsync(bookingId)).Last();
        cancellationTransition.FromStatus.Should().Be(BookingStatus.Confirmed);
        cancellationTransition.ToStatus.Should().Be(BookingStatus.CancelledByTraveler);
        cancellationTransition.RefundTetri.Should().Be(outcome.RefundTetri);
        cancelledBooking.StatusChangedAtUtc.Should().Be(cancellationTransition.AtUtc);
        using (var scope = factory.Services.CreateScope())
        {
            var calculator = scope.ServiceProvider.GetRequiredService<BookingRefundCalculator>();
            calculator.Calculate(
                cancelledBooking.TotalTetri,
                cancellationTransition.FromStatus!.Value,
                cancelledBooking.PickupAtUtc,
                cancellationTransition.AtUtc,
                BookingCancellationCause.Traveler)
                .Should().Be(outcome.RefundTetri,
                    "the authoritative amount uses the persisted transition instant");
        }
        (await GetOfferAsync(offerId)).Status.Should().Be(
            DispatchOfferStatus.Confirmed, "the offer records who had been assigned");
    }

    [Fact]
    public async Task CancelByTraveler_ShouldAnswerIdempotently_WhenCancelledTwice()
    {
        var routeId = await SeedRouteAsync();
        var bookingId = await CreateBookingAsync(routeId);
        var first = await WithMachineAsync(m =>
            m.CancelByTravelerAsync(bookingId, BookingActor.Traveler));

        var outcome = await WithMachineAsync(m =>
            m.CancelByTravelerAsync(bookingId, BookingActor.Traveler));

        outcome.Outcome.Should().Be(BookingCancelOutcome.AlreadyCancelled);
        outcome.RefundTetri.Should().Be(first.RefundTetri,
            "a replay uses the authoritative amount persisted on the original transition");
        (await GetTransitionsAsync(bookingId)).Should().HaveCount(2);
    }

    [Fact]
    public async Task CancelByTraveler_ShouldReturnNotAllowed_WhenBookingCompleted()
    {
        var routeId = await SeedRouteAsync();
        var driverId = await CreateDriverAsync();
        var bookingId = await CreateBookingAsync(routeId);
        await WithMachineAsync(m => m.ConfirmOfferAsync(AddOfferAsync(bookingId, driverId).Result));
        await WithMachineAsync(m => m.CompleteAsync(bookingId, BookingActor.System));

        var outcome = await WithMachineAsync(m =>
            m.CancelByTravelerAsync(bookingId, BookingActor.Traveler));

        outcome.Outcome.Should().Be(BookingCancelOutcome.NotAllowed);
        outcome.RefundTetri.Should().BeNull();
        (await GetBookingAsync(bookingId)).Status.Should().Be(BookingStatus.Completed);
    }

    [Fact]
    public async Task CancelByDriver_ShouldCancelConfirmedBooking_WithAdminActor()
    {
        var routeId = await SeedRouteAsync();
        var driverId = await CreateDriverAsync();
        var bookingId = await CreateBookingAsync(routeId);
        await WithMachineAsync(m => m.ConfirmOfferAsync(AddOfferAsync(bookingId, driverId).Result));

        var outcome = await WithMachineAsync(m =>
            m.CancelByDriverAsync(bookingId, BookingActor.ForAdmin(42), "driver unavailable"));

        outcome.Should().Be(BookingCancelOutcome.Cancelled);
        (await GetBookingAsync(bookingId)).Status.Should().Be(BookingStatus.CancelledByDriver);
        var last = (await GetTransitionsAsync(bookingId)).Last();
        last.ActorType.Should().Be(BookingActorType.Admin);
        last.ActorId.Should().Be(42);
        (await GetOutboxAsync(OutboxMessageTypes.EmailBookingCancelledByDriver, "bookingId", bookingId))
            .Should().ContainSingle();
    }

    [Fact]
    public async Task CancelByDriver_ShouldReturnNotAllowed_WhenBookingNotConfirmed()
    {
        var routeId = await SeedRouteAsync();
        var bookingId = await CreateBookingAsync(routeId);

        var outcome = await WithMachineAsync(m =>
            m.CancelByDriverAsync(bookingId, BookingActor.ForAdmin(42)));

        outcome.Should().Be(BookingCancelOutcome.NotAllowed);
        (await GetBookingAsync(bookingId)).Status.Should().Be(BookingStatus.PendingConfirmation);
    }

    // --- Expiry, completion, payment states ---

    [Fact]
    public async Task Expire_ShouldExpireBookingAndOpenOffers_AndBeIdempotent()
    {
        var routeId = await SeedRouteAsync();
        var driverId = await CreateDriverAsync();
        var bookingId = await CreateBookingAsync(routeId);
        var offerId = await AddOfferAsync(bookingId, driverId);

        var first = await WithMachineAsync(m => m.ExpireAsync(bookingId));
        var second = await WithMachineAsync(m => m.ExpireAsync(bookingId));

        first.Should().BeTrue();
        second.Should().BeFalse("the booking already left the confirmation window");
        (await GetBookingAsync(bookingId)).Status.Should().Be(BookingStatus.Expired);
        (await GetOfferAsync(offerId)).Status.Should().Be(DispatchOfferStatus.Expired);
        (await GetOutboxAsync(OutboxMessageTypes.EmailBookingExpired, "bookingId", bookingId))
            .Should().ContainSingle();
        (await GetTransitionsAsync(bookingId)).Should().HaveCount(2);
    }

    [Fact]
    public async Task Complete_ShouldCompleteConfirmedBooking_AndBeIdempotent()
    {
        var routeId = await SeedRouteAsync();
        var driverId = await CreateDriverAsync();
        var bookingId = await CreateBookingAsync(routeId);
        await WithMachineAsync(m => m.ConfirmOfferAsync(AddOfferAsync(bookingId, driverId).Result));

        var first = await WithMachineAsync(m => m.CompleteAsync(bookingId, BookingActor.System));
        var second = await WithMachineAsync(m => m.CompleteAsync(bookingId, BookingActor.System));

        first.Should().BeTrue();
        second.Should().BeFalse();
        (await GetBookingAsync(bookingId)).Status.Should().Be(BookingStatus.Completed);
    }

    [Fact]
    public async Task MarkPaymentSecured_ShouldOpenConfirmationWindow_FromPendingPayment()
    {
        var routeId = await SeedRouteAsync();
        var bookingId = await CreateBookingAsync(routeId, status: BookingStatus.PendingPayment);

        var moved = await WithMachineAsync(m => m.MarkPaymentSecuredAsync(bookingId));
        var duplicate = await WithMachineAsync(m => m.MarkPaymentSecuredAsync(bookingId));

        moved.Should().BeTrue();
        duplicate.Should().BeFalse();
        var booking = await GetBookingAsync(bookingId);
        booking.Status.Should().Be(BookingStatus.PendingConfirmation);
    }

    [Fact]
    public async Task Abandon_ShouldAbandonBooking_FromPendingPaymentOnly()
    {
        var routeId = await SeedRouteAsync();
        var abandonable = await CreateBookingAsync(routeId, status: BookingStatus.PendingPayment);
        var dispatched = await CreateBookingAsync(routeId);

        (await WithMachineAsync(m => m.AbandonAsync(abandonable))).Should().BeTrue();
        (await WithMachineAsync(m => m.AbandonAsync(dispatched))).Should().BeFalse();

        (await GetBookingAsync(abandonable)).Status.Should().Be(BookingStatus.Abandoned);
        (await GetBookingAsync(dispatched)).Status.Should().Be(BookingStatus.PendingConfirmation);
    }

    // --- Reassign ---

    [Fact]
    public async Task Reassign_ShouldMoveConfirmedBookingToNewDriver()
    {
        var routeId = await SeedRouteAsync();
        var outgoingDriver = await CreateDriverAsync();
        var incomingDriver = await CreateDriverAsync(commissionOverride: 12m);
        var bookingId = await CreateBookingAsync(routeId);
        var outgoingOffer = await AddOfferAsync(bookingId, outgoingDriver);
        await WithMachineAsync(m => m.ConfirmOfferAsync(outgoingOffer));

        var outcome = await WithMachineAsync(m =>
            m.ReassignAsync(bookingId, incomingDriver, BookingActor.ForAdmin(7)));

        outcome.Should().Be(ReassignOutcome.Reassigned);
        var booking = await GetBookingAsync(bookingId);
        booking.Status.Should().Be(BookingStatus.Confirmed);
        booking.DriverId.Should().Be(incomingDriver);
        booking.CommissionPct.Should().Be(12m, "the incoming driver earns under their own terms");

        (await GetOfferAsync(outgoingOffer)).Status.Should().Be(DispatchOfferStatus.Superseded);
        var incomingOffer = await WithDbAsync(db => db.BookingDispatchOffers.SingleAsync(
            o => o.BookingId == bookingId && o.DriverId == incomingDriver));
        incomingOffer.Status.Should().Be(DispatchOfferStatus.Confirmed);
        incomingOffer.Note.Should().Be(OfferNotes.AdminReassign);

        var last = (await GetTransitionsAsync(bookingId)).Last();
        last.FromStatus.Should().Be(BookingStatus.Confirmed);
        last.ToStatus.Should().Be(BookingStatus.Confirmed);
        last.ActorType.Should().Be(BookingActorType.Admin);
        last.Note.Should().Contain($"driver {outgoingDriver}").And.Contain($"{incomingDriver}");

        (await GetOutboxAsync(OutboxMessageTypes.EmailDriverDetailsUpdated, "bookingId", bookingId))
            .Should().ContainSingle();
    }

    [Fact]
    public async Task Reassign_ShouldReturnDateConflict_WhenIncomingDriverBusyThatDate()
    {
        var routeId = await SeedRouteAsync();
        var outgoingDriver = await CreateDriverAsync();
        var busyDriver = await CreateDriverAsync();
        var busyBooking = await CreateBookingAsync(routeId);
        await WithMachineAsync(m => m.ConfirmOfferAsync(AddOfferAsync(busyBooking, busyDriver).Result));
        var bookingId = await CreateBookingAsync(routeId);
        await WithMachineAsync(m => m.ConfirmOfferAsync(AddOfferAsync(bookingId, outgoingDriver).Result));

        var outcome = await WithMachineAsync(m =>
            m.ReassignAsync(bookingId, busyDriver, BookingActor.ForAdmin(7)));

        outcome.Should().Be(ReassignOutcome.DateConflict);
        var booking = await GetBookingAsync(bookingId);
        booking.DriverId.Should().Be(outgoingDriver, "a failed reassignment changes nothing");
        booking.Status.Should().Be(BookingStatus.Confirmed);
    }

    [Fact]
    public async Task Reassign_ShouldRepurposeExistingOfferRow_WhenIncomingDriverWasOffered()
    {
        var routeId = await SeedRouteAsync();
        var winnerDriver = await CreateDriverAsync();
        var loserDriver = await CreateDriverAsync();
        var bookingId = await CreateBookingAsync(routeId);
        var winnerOffer = await AddOfferAsync(bookingId, winnerDriver);
        var loserOffer = await AddOfferAsync(bookingId, loserDriver);
        await WithMachineAsync(m => m.ConfirmOfferAsync(winnerOffer));

        var outcome = await WithMachineAsync(m =>
            m.ReassignAsync(bookingId, loserDriver, BookingActor.ForAdmin(7)));

        outcome.Should().Be(ReassignOutcome.Reassigned);
        var reusedOffer = await GetOfferAsync(loserOffer);
        reusedOffer.Status.Should().Be(DispatchOfferStatus.Confirmed);
        reusedOffer.Note.Should().Be(OfferNotes.AdminReassign);
        var offerCount = await WithDbAsync(db => db.BookingDispatchOffers.CountAsync(
            o => o.BookingId == bookingId && o.DriverId == loserDriver));
        offerCount.Should().Be(1, "one offer row per driver per booking");
    }

    [Fact]
    public async Task Reassign_ShouldRejectIneligibleTargets()
    {
        var routeId = await SeedRouteAsync();
        var driverId = await CreateDriverAsync();
        var vettingDriver = await CreateDriverAsync(status: DriverStatus.Vetting);
        var bookingId = await CreateBookingAsync(routeId);
        await WithMachineAsync(m => m.ConfirmOfferAsync(AddOfferAsync(bookingId, driverId).Result));

        (await WithMachineAsync(m => m.ReassignAsync(bookingId, vettingDriver, BookingActor.ForAdmin(7))))
            .Should().Be(ReassignOutcome.DriverNotEligible);
        (await WithMachineAsync(m => m.ReassignAsync(bookingId, driverId, BookingActor.ForAdmin(7))))
            .Should().Be(ReassignOutcome.SameDriver);
        (await WithMachineAsync(m => m.ReassignAsync(-1, driverId, BookingActor.ForAdmin(7))))
            .Should().Be(ReassignOutcome.NotFound);

        var pendingBooking = await CreateBookingAsync(routeId, travelDate: TravelDate.AddDays(2));
        (await WithMachineAsync(m => m.ReassignAsync(pendingBooking, driverId, BookingActor.ForAdmin(7))))
            .Should().Be(ReassignOutcome.NotConfirmed);
    }
}
