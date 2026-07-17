using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Api.Domain;
using Api.Infrastructure;
using Api.Infrastructure.Turnstile;
using Api.Modules.Booking;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace Api.Tests;

[Collection(PostgresCollection.Name)]
public class BookingSubmitEndpointsTests(PostgresApiFactory factory)
{
    [Fact]
    public async Task SubmitThenConfirm_ShouldPersistSnapshotHistoryOfferAndOutbox()
    {
        var seed = await SeedBookableSelectionAsync();
        var request = CreateRequest(seed);
        factory.Turnstile.Reset();
        using var client = factory.CreateClient();

        var response = await client.PostAsJsonAsync("/api/v1/bookings", request);

        response.StatusCode.Should().Be(HttpStatusCode.Created);
        var submitted = (await response.Content.ReadFromJsonAsync<BookingSubmitResponse>())!;
        submitted.PublicCode.Should().MatchRegex(@"^GT-\d{4}-\d{6}$");
        submitted.Status.Should().Be("pending_confirmation");
        submitted.TotalTetri.Should().Be(13_300);
        submitted.OfferCount.Should().Be(1);
        factory.Turnstile.CallCount.Should().Be(1);

        long offerId;
        await using (var scope = factory.Services.CreateAsyncScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            var booking = await db.Bookings
                .Include(row => row.AddOns)
                .SingleAsync(row => row.PublicCode == submitted.PublicCode);
            booking.Status.Should().Be(BookingStatus.PendingConfirmation);
            booking.Source.Should().Be(BookingSource.Web);
            booking.PaymentMethod.Should().Be(PaymentMethod.Online);
            booking.CollectedBy.Should().Be(CollectedBy.Platform);
            booking.PickupAtUtc.Should().BeCloseTo(
                TbilisiTime.ToUtc(request.TravelDate, request.PickupTime),
                TimeSpan.FromMicroseconds(1));
            booking.TotalTetri.Should().Be(13_300);
            booking.AddOns.Should().ContainSingle().Which.PriceTetri.Should().Be(750);

            using var snapshot = JsonDocument.Parse(booking.PriceSnapshotJson);
            snapshot.RootElement.GetProperty("totalTetri").GetInt32().Should().Be(13_300);
            snapshot.RootElement.GetProperty("addOns")[0].GetProperty("code").GetString()
                .Should().Be(seed.AddOnCode);

            var transition = await db.BookingStateTransitions.SingleAsync(row => row.BookingId == booking.Id);
            transition.FromStatus.Should().BeNull();
            transition.ToStatus.Should().Be(BookingStatus.PendingConfirmation);
            transition.ActorType.Should().Be(BookingActorType.Traveler);

            var offer = await db.BookingDispatchOffers.SingleAsync(row => row.BookingId == booking.Id);
            offer.DriverId.Should().Be(seed.DriverId);
            offer.Status.Should().Be(DispatchOfferStatus.Pending);
            offerId = offer.Id;

            var messageTypes = await db.OutboxMessages
                .Where(message => EF.Functions.JsonContains(
                    message.PayloadJson, $$"""{"bookingId":{{booking.Id}}}"""))
                .Select(message => message.Type)
                .ToListAsync();
            messageTypes.Should().Contain(OutboxMessageTypes.EmailBookingReceived);

            (await db.OutboxMessages.AnyAsync(message =>
                message.Type == OutboxMessageTypes.TelegramDispatchOffer
                && EF.Functions.JsonContains(message.PayloadJson, $$"""{"offerId":{{offer.Id}}}""")))
                .Should().BeTrue();
        }

        await using (var scope = factory.Services.CreateAsyncScope())
        {
            var machine = scope.ServiceProvider.GetRequiredService<IBookingStateMachine>();
            (await machine.ConfirmOfferAsync(offerId)).Should().Be(OfferActionResult.Confirmed);
        }

        await using (var scope = factory.Services.CreateAsyncScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            var booking = await db.Bookings.SingleAsync(row => row.PublicCode == submitted.PublicCode);
            booking.Status.Should().Be(BookingStatus.Confirmed);
            booking.DriverId.Should().Be(seed.DriverId);
            (await db.BookingStateTransitions.CountAsync(row => row.BookingId == booking.Id))
                .Should().Be(2);
        }
    }

    [Fact]
    public async Task Submit_ShouldRejectUnavailableDriver_WithoutConsumingVerificationOrCreatingBooking()
    {
        var seed = await SeedBookableSelectionAsync();
        var request = CreateRequest(seed);
        await using (var scope = factory.Services.CreateAsyncScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            db.DriverAvailabilityBlocks.Add(new DriverAvailabilityBlock
            {
                DriverId = seed.DriverId,
                Date = request.TravelDate,
            });
            await db.SaveChangesAsync();
        }
        factory.Turnstile.Reset();
        using var client = factory.CreateClient();

        var response = await client.PostAsJsonAsync("/api/v1/bookings", request);

        response.StatusCode.Should().Be(HttpStatusCode.Conflict);
        factory.Turnstile.CallCount.Should().Be(0);
        (await BookingExistsAsync(request.ContactEmail)).Should().BeFalse();
    }

    [Theory]
    [InlineData(TurnstileVerificationResult.Rejected, HttpStatusCode.BadRequest)]
    [InlineData(TurnstileVerificationResult.Unavailable, HttpStatusCode.ServiceUnavailable)]
    public async Task Submit_ShouldFailClosed_WhenVerificationDoesNotSucceed(
        TurnstileVerificationResult verificationResult,
        HttpStatusCode expectedStatus)
    {
        var seed = await SeedBookableSelectionAsync();
        var request = CreateRequest(seed);
        factory.Turnstile.Reset(verificationResult);
        using var client = factory.CreateClient();

        var response = await client.PostAsJsonAsync("/api/v1/bookings", request);

        response.StatusCode.Should().Be(expectedStatus);
        factory.Turnstile.CallCount.Should().Be(1);
        (await BookingExistsAsync(request.ContactEmail)).Should().BeFalse();
        factory.Turnstile.Reset();
    }

    [Theory]
    [InlineData(12)]
    [InlineData(4344)] // 181 days
    public async Task Submit_ShouldRejectPickupOutsideConfiguredWindow(int hoursFromNow)
    {
        var seed = new BookableSeed("validation-only-route", "validation_only_addon", 1);
        var request = CreateRequest(seed, TimeSpan.FromHours(hoursFromNow));
        factory.Turnstile.Reset();
        using var client = factory.CreateClient();

        var response = await client.PostAsJsonAsync("/api/v1/bookings", request);

        response.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        factory.Turnstile.CallCount.Should().Be(0);
    }

    [Fact]
    public async Task Submit_ShouldRejectPassengerCountOutsideSelectedClass()
    {
        var seed = await SeedBookableSelectionAsync();
        var request = CreateRequest(seed) with { Pax = 4 };
        factory.Turnstile.Reset();
        using var client = factory.CreateClient();

        var response = await client.PostAsJsonAsync("/api/v1/bookings", request);

        response.StatusCode.Should().Be(HttpStatusCode.UnprocessableEntity);
        factory.Turnstile.CallCount.Should().Be(0);
        (await BookingExistsAsync(request.ContactEmail)).Should().BeFalse();
    }

    private async Task<BookableSeed> SeedBookableSelectionAsync()
    {
        var suffix = Guid.NewGuid().ToString("n");
        var routeSlug = $"submit-route-{suffix}";
        var addOnCode = $"submit_addon_{suffix}";
        await using var scope = factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var departure = new Place
        {
            Slug = $"submit-place-{suffix}",
            NameEn = "Submit Test Place",
            Region = "Test Region",
        };
        var route = new RouteProduct
        {
            Slug = routeSlug,
            TitleEn = "Submit Test Route",
            SummaryEn = "A synthetic route for booking submission tests.",
            Type = RouteType.Transfer,
            DurationHours = 1,
            DeparturePlace = departure,
            Published = true,
            Prices =
            [
                new PriceMatrixEntry { VehicleClassId = 1, PriceTetri = 12_550 },
            ],
        };
        var addOn = new AddOn
        {
            Code = addOnCode,
            NameEn = "Submit test extra",
            PriceTetri = 750,
            Active = true,
        };
        var driver = new Driver
        {
            DisplayName = $"Submit Driver {suffix}"[..30],
            Photo = "drivers/submit-test.webp",
            Status = DriverStatus.Active,
            Vehicles =
            [
                new Vehicle
                {
                    VehicleClassId = 1,
                    Make = "Test",
                    Model = "Vehicle",
                    Year = 2025,
                    Plate = $"S{suffix[..8]}",
                    Seats = 4,
                },
            ],
        };

        db.AddRange(route, addOn, driver);
        await db.SaveChangesAsync();
        return new BookableSeed(routeSlug, addOnCode, driver.Id);
    }

    private static BookingSubmitRequest CreateRequest(
        BookableSeed seed,
        TimeSpan? pickupOffset = null)
    {
        var instant = DateTimeOffset.UtcNow.Add(pickupOffset ?? TimeSpan.FromHours(48));
        var local = TimeZoneInfo.ConvertTime(instant, TbilisiTime.Zone);
        var suffix = Guid.NewGuid().ToString("n");
        return new BookingSubmitRequest(
            seed.RouteSlug,
            DateOnly.FromDateTime(local.DateTime),
            TimeOnly.FromDateTime(local.DateTime),
            "Test hotel lobby",
            "Test destination",
            "sedan",
            2,
            [seed.AddOnCode],
            null,
            "Test booking notes",
            "Test Traveler",
            $"traveler-{suffix}@example.test",
            "+995 000 000 000",
            "en",
            "direct",
            seed.DriverId,
            "test-turnstile-token");
    }

    private async Task<bool> BookingExistsAsync(string contactEmail)
    {
        await using var scope = factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        return await db.Bookings.AnyAsync(booking => booking.ContactEmail == contactEmail);
    }

    private sealed record BookableSeed(string RouteSlug, string AddOnCode, long DriverId);
}
