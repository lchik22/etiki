using System.Net;
using System.Net.Http.Json;
using Api.Domain;
using Api.Infrastructure;
using Api.Modules.Booking;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace Api.Tests;

[Collection(PostgresCollection.Name)]
public class BookingQuoteEndpointsTests(PostgresApiFactory factory)
{
    private const string PublishedRouteSlug = "booking-quote-test-route";
    private const string DraftRouteSlug = "booking-quote-test-draft";
    private const string ActiveAddOnCode = "booking_quote_test_extra";
    private const string InactiveAddOnCode = "booking_quote_test_inactive";

    [Fact]
    public async Task GetOptions_ShouldPublishTheConfiguredBookingWindow()
    {
        using var client = factory.CreateClient();

        var options = (await client.GetFromJsonAsync<BookingOptionsResponse>(
            "/api/v1/bookings/options"))!;

        options.MinLeadTimeHours.Should().Be(24);
        options.MaxBookingHorizonDays.Should().Be(180);
        options.EarliestTravelDate.Should().BeOnOrAfter(
            DateOnly.FromDateTime(DateTime.UtcNow));
        options.LatestTravelDate.Should().BeAfter(options.EarliestTravelDate);
    }

    /// <summary>
    /// The public cancellation page states these tiers, so a tier that does not
    /// describe what the calculator pays is a refund promise the platform does
    /// not honour. Asserting the two against each other is what keeps the page
    /// and the calculator from drifting apart.
    /// </summary>
    [Fact]
    public async Task GetOptions_ShouldPublishTheCancellationTiers_TheRefundCalculatorApplies()
    {
        using var client = factory.CreateClient();

        var policy = (await client.GetFromJsonAsync<BookingOptionsResponse>(
            "/api/v1/bookings/options"))!.CancellationPolicy;

        using var scope = factory.Services.CreateScope();
        var calculator = scope.ServiceProvider.GetRequiredService<BookingRefundCalculator>();
        const int total = 10_000;
        var pickupAtUtc = DateTime.UtcNow.AddDays(30);

        int RefundWithNotice(TimeSpan notice) => calculator.Calculate(
            total,
            BookingStatus.Confirmed,
            pickupAtUtc,
            pickupAtUtc - notice,
            BookingCancellationCause.Traveler);

        RefundWithNotice(TimeSpan.FromHours(policy.FullRefundHours))
            .Should().Be(total);
        RefundWithNotice(TimeSpan.FromHours(policy.PartialRefundHours))
            .Should().Be(total * policy.PartialRefundPct / 100);
        RefundWithNotice(TimeSpan.FromHours(policy.PartialRefundHours) - TimeSpan.FromMinutes(1))
            .Should().Be(0);

        // The page states this rule beside the table as an unconditional promise.
        calculator.Calculate(
                total,
                BookingStatus.PendingConfirmation,
                pickupAtUtc,
                pickupAtUtc.AddMinutes(-1),
                BookingCancellationCause.Traveler)
            .Should().Be(total);
    }

    [Fact]
    public async Task Quote_ShouldReturnPriceMatrixBreakdown_WithActiveAddOns()
    {
        await SeedQuoteCatalogAsync();
        using var client = factory.CreateClient();

        var response = await client.PostAsJsonAsync(
            "/api/v1/bookings/quote",
            QuoteRequest(PublishedRouteSlug, "sedan", [ActiveAddOnCode]));

        response.EnsureSuccessStatusCode();
        var quote = (await response.Content.ReadFromJsonAsync<BookingQuoteResponse>())!;
        quote.RouteSlug.Should().Be(PublishedRouteSlug);
        quote.VehicleClassCode.Should().Be("sedan");
        quote.RoutePriceTetri.Should().Be(12_550);
        quote.AddOns.Should().ContainSingle().Which.Should().Be(
            new BookingQuoteAddOnResponse(ActiveAddOnCode, "Test extra", 750));
        quote.TotalTetri.Should().Be(13_300);
    }

    [Fact]
    public async Task Quote_ShouldRejectDuplicateAddOnCodes()
    {
        using var client = factory.CreateClient();

        var response = await client.PostAsJsonAsync(
            "/api/v1/bookings/quote",
            QuoteRequest(
                PublishedRouteSlug,
                "sedan",
                [ActiveAddOnCode, ActiveAddOnCode]));

        response.StatusCode.Should().Be(HttpStatusCode.BadRequest);
    }

    [Fact]
    public async Task Quote_ShouldRejectANullAddOnList_WithValidationProblem()
    {
        using var client = factory.CreateClient();

        var response = await client.PostAsJsonAsync(
            "/api/v1/bookings/quote",
            new
            {
                routeSlug = PublishedRouteSlug,
                travelDate = FuturePickup().Date,
                pickupTime = FuturePickup().Time,
                vehicleClassCode = "sedan",
                pax = 2,
                addOnCodes = (string[]?)null,
            });

        response.StatusCode.Should().Be(HttpStatusCode.BadRequest);
    }

    [Fact]
    public async Task Quote_ShouldHideUnpublishedRoutes()
    {
        await SeedQuoteCatalogAsync();
        using var client = factory.CreateClient();

        var response = await client.PostAsJsonAsync(
            "/api/v1/bookings/quote",
            QuoteRequest(DraftRouteSlug, "sedan", []));

        response.StatusCode.Should().Be(HttpStatusCode.NotFound);
    }

    [Fact]
    public async Task Quote_ShouldRejectAClassWithoutARoutePrice()
    {
        await SeedQuoteCatalogAsync();
        using var client = factory.CreateClient();

        var response = await client.PostAsJsonAsync(
            "/api/v1/bookings/quote",
            QuoteRequest(PublishedRouteSlug, "minivan", []));

        response.StatusCode.Should().Be(HttpStatusCode.UnprocessableEntity);
    }

    [Fact]
    public async Task Quote_ShouldRejectInactiveAddOns()
    {
        await SeedQuoteCatalogAsync();
        using var client = factory.CreateClient();

        var response = await client.PostAsJsonAsync(
            "/api/v1/bookings/quote",
            QuoteRequest(PublishedRouteSlug, "sedan", [InactiveAddOnCode]));

        response.StatusCode.Should().Be(HttpStatusCode.UnprocessableEntity);
        (await response.Content.ReadAsStringAsync()).Should().Contain(InactiveAddOnCode);
    }

    [Fact]
    public async Task Quote_ShouldRejectPickupInsideMinimumLeadTime()
    {
        using var client = factory.CreateClient();

        var response = await client.PostAsJsonAsync(
            "/api/v1/bookings/quote",
            QuoteRequest(PublishedRouteSlug, "sedan", [], pickupOffset: TimeSpan.FromHours(12)));

        response.StatusCode.Should().Be(HttpStatusCode.BadRequest);
    }

    [Fact]
    public async Task Quote_ShouldRejectPickupBeyondMaximumHorizon()
    {
        using var client = factory.CreateClient();

        var response = await client.PostAsJsonAsync(
            "/api/v1/bookings/quote",
            QuoteRequest(PublishedRouteSlug, "sedan", [], pickupOffset: TimeSpan.FromDays(181)));

        response.StatusCode.Should().Be(HttpStatusCode.BadRequest);
    }

    [Fact]
    public async Task Quote_ShouldRejectPassengerCountOutsideVehicleClassCapacity()
    {
        await SeedQuoteCatalogAsync();
        using var client = factory.CreateClient();

        var response = await client.PostAsJsonAsync(
            "/api/v1/bookings/quote",
            QuoteRequest(PublishedRouteSlug, "sedan", [], pax: 4));

        response.StatusCode.Should().Be(HttpStatusCode.UnprocessableEntity);
    }

    private static BookingQuoteRequest QuoteRequest(
        string routeSlug,
        string vehicleClassCode,
        string[] addOnCodes,
        int pax = 2,
        TimeSpan? pickupOffset = null)
    {
        var pickup = FuturePickup(pickupOffset);
        return new BookingQuoteRequest(
            routeSlug,
            pickup.Date,
            pickup.Time,
            vehicleClassCode,
            pax,
            addOnCodes);
    }

    private static (DateOnly Date, TimeOnly Time) FuturePickup(TimeSpan? offset = null)
    {
        var instant = DateTimeOffset.UtcNow.Add(offset ?? TimeSpan.FromHours(48));
        var local = TimeZoneInfo.ConvertTime(instant, TbilisiTime.Zone);
        return (DateOnly.FromDateTime(local.DateTime), TimeOnly.FromDateTime(local.DateTime));
    }

    private async Task SeedQuoteCatalogAsync()
    {
        using var scope = factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        if (await db.RouteProducts.AnyAsync(route => route.Slug == PublishedRouteSlug))
        {
            return;
        }

        var sedanId = await db.VehicleClasses
            .Where(vehicleClass => vehicleClass.Code == "sedan")
            .Select(vehicleClass => vehicleClass.Id)
            .SingleAsync();
        var departure = new Place
        {
            Slug = "booking-quote-test-departure",
            NameEn = "Quote Test Departure",
            Region = "Test Region",
        };
        var publishedRoute = new RouteProduct
        {
            Slug = PublishedRouteSlug,
            TitleEn = "Booking Quote Test Route",
            SummaryEn = "A route used to verify booking quotes.",
            Type = RouteType.Transfer,
            DurationHours = 1,
            DeparturePlace = departure,
            Published = true,
            Prices =
            [
                new PriceMatrixEntry { VehicleClassId = sedanId, PriceTetri = 12_550 },
            ],
        };
        var draftRoute = new RouteProduct
        {
            Slug = DraftRouteSlug,
            TitleEn = "Booking Quote Test Draft",
            SummaryEn = "An unpublished route used to verify quote visibility.",
            Type = RouteType.Transfer,
            DurationHours = 1,
            DeparturePlace = departure,
            Published = false,
        };
        var activeAddOn = new AddOn
        {
            Code = ActiveAddOnCode,
            NameEn = "Test extra",
            PriceTetri = 750,
            Active = true,
        };
        var inactiveAddOn = new AddOn
        {
            Code = InactiveAddOnCode,
            NameEn = "Inactive test extra",
            PriceTetri = 500,
            Active = false,
        };

        db.AddRange(publishedRoute, draftRoute, activeAddOn, inactiveAddOn);
        await db.SaveChangesAsync();
    }
}
