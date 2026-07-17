using System.Net;
using System.Net.Http.Json;
using Api.Domain;
using Api.Infrastructure;
using Api.Modules.Catalog;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace Api.Tests;

[Collection(PostgresCollection.Name)]
public class CatalogEndpointsTests(PostgresApiFactory factory)
{
    private const string PublishedRouteSlug = "test-mountain-day-trip";
    private const string UnpublishedRouteSlug = "test-draft-transfer";
    private const string ActiveAddOnCode = "test-catalog-child-seat";
    private const string RetiredAddOnCode = "test-catalog-retired-extra";

    // Deliberately distinctive values so leak assertions cannot match by accident.
    private const string ActiveDriverPlate = "TT-777-TT";
    private const long ActiveDriverTelegramChatId = 987654321;

    [Fact]
    public async Task VehicleClasses_ShouldBeSeededByMigration()
    {
        using var scope = factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();

        var codes = await db.VehicleClasses.OrderBy(c => c.Id).Select(c => c.Code).ToListAsync();
        codes.Should().Equal("sedan", "minivan", "suv4x4");
    }

    [Fact]
    public async Task ListRoutes_ShouldReturnOnlyPublishedRoutes_WithMinimumPriceInGel()
    {
        await SeedCatalogAsync();
        using var client = factory.CreateClient();

        var routes = (await client.GetFromJsonAsync<List<RouteSummaryResponse>>("/api/v1/routes"))!;

        routes.Should().ContainSingle(r => r.Slug == PublishedRouteSlug);
        routes.Should().NotContain(r => r.Slug == UnpublishedRouteSlug);

        var route = routes.Single(r => r.Slug == PublishedRouteSlug);
        route.Type.Should().Be("day_trip");
        route.DeparturePlaceNameEn.Should().Be("Test Capital");
        route.PriceFromTetri.Should().Be(12550);
        route.PriceFromGel.Should().Be("125.50");
    }

    [Fact]
    public async Task GetRoute_ShouldReturnOrderedStopsAndFullPriceTable()
    {
        await SeedCatalogAsync();
        using var client = factory.CreateClient();

        var route = (await client.GetFromJsonAsync<RouteDetailResponse>(
            $"/api/v1/routes/{PublishedRouteSlug}"))!;

        route.Type.Should().Be("day_trip");
        route.ActiveMonthFrom.Should().Be(4);
        route.ActiveMonthTo.Should().Be(10);
        route.DeparturePlace.Slug.Should().Be("test-capital");

        // Stops were inserted in reverse; the API must order by stop sequence.
        route.Stops.Select(s => s.Order).Should().Equal(1, 2);
        route.Stops[0].Place.Slug.Should().Be("test-fortress");
        route.Stops[1].Place.OpenMonthFrom.Should().Be(4);
        route.Stops[1].NoteEn.Should().Be("Test lunch stop.");

        route.Prices.Select(p => p.VehicleClassCode).Should().Equal("sedan", "minivan", "suv4x4");
        route.Prices[0].PriceTetri.Should().Be(12550);
        route.Prices[0].PriceGel.Should().Be("125.50");
        route.Prices[2].PriceGel.Should().Be("225.50");
    }

    [Fact]
    public async Task GetRoute_ShouldReturnNotFound_WhenRouteIsUnpublished()
    {
        await SeedCatalogAsync();
        using var client = factory.CreateClient();

        var response = await client.GetAsync($"/api/v1/routes/{UnpublishedRouteSlug}");
        response.StatusCode.Should().Be(HttpStatusCode.NotFound);
    }

    [Fact]
    public async Task GetRoute_ShouldReturnNotFound_WhenSlugIsUnknown()
    {
        using var client = factory.CreateClient();

        var response = await client.GetAsync("/api/v1/routes/no-such-route");
        response.StatusCode.Should().Be(HttpStatusCode.NotFound);
    }

    [Fact]
    public async Task ListRoutes_ShouldFilterByTag_OnStopsAndDeparture()
    {
        await SeedCatalogAsync();
        using var client = factory.CreateClient();

        // "history" tags a stop; "test-city" tags the departure place.
        var byStopTag = (await client.GetFromJsonAsync<List<RouteSummaryResponse>>(
            "/api/v1/routes?tag=history"))!;
        byStopTag.Should().Contain(r => r.Slug == PublishedRouteSlug);

        var byDepartureTag = (await client.GetFromJsonAsync<List<RouteSummaryResponse>>(
            "/api/v1/routes?tag=test-city"))!;
        byDepartureTag.Should().Contain(r => r.Slug == PublishedRouteSlug);
        // The draft route shares the departure place; publishing still gates the list.
        byDepartureTag.Should().NotContain(r => r.Slug == UnpublishedRouteSlug);
    }

    [Fact]
    public async Task ListRoutes_ShouldReturnNothing_WhenTagMatchesNoPlace()
    {
        await SeedCatalogAsync();
        using var client = factory.CreateClient();

        var routes = (await client.GetFromJsonAsync<List<RouteSummaryResponse>>(
            "/api/v1/routes?tag=test-no-such-tag"))!;

        routes.Should().NotContain(r => r.Slug == PublishedRouteSlug);
    }

    [Fact]
    public async Task ListAddOns_ShouldReturnOnlyActiveAddOns_WithGelPrices()
    {
        await SeedAddOnsAsync();
        using var client = factory.CreateClient();

        var addOns = (await client.GetFromJsonAsync<List<AddOnResponse>>("/api/v1/addons"))!;

        addOns.Should().NotContain(a => a.Code == RetiredAddOnCode);

        var addOn = addOns.Should().ContainSingle(a => a.Code == ActiveAddOnCode).Subject;
        addOn.NameEn.Should().Be("Test Child Seat");
        addOn.PriceTetri.Should().Be(2550);
        addOn.PriceGel.Should().Be("25.50");
    }

    [Fact]
    public async Task ListDrivers_ShouldReturnOnlyActiveDrivers()
    {
        await SeedCatalogAsync();
        using var client = factory.CreateClient();

        var drivers = (await client.GetFromJsonAsync<List<PublicDriverResponse>>("/api/v1/drivers"))!;

        drivers.Should().ContainSingle(d => d.DisplayName == "Test Active Driver");
        drivers.Should().NotContain(d => d.DisplayName == "Test Vetting Driver");

        var driver = drivers.Single(d => d.DisplayName == "Test Active Driver");
        driver.Languages.Should().Equal("en", "ka");
        driver.Vehicles.Should().ContainSingle().Which.VehicleClassCode.Should().Be("sedan");
    }

    [Fact]
    public async Task GetDriver_ShouldReturnTheActiveDriversPublicProfile()
    {
        await SeedCatalogAsync();
        using var client = factory.CreateClient();
        var id = await ActiveDriverIdAsync();

        var driver = (await client.GetFromJsonAsync<PublicDriverResponse>($"/api/v1/drivers/{id}"))!;

        driver.DisplayName.Should().Be("Test Active Driver");
        driver.BioEn.Should().Be("Test bio.");
        driver.Languages.Should().Equal("en", "ka");
        driver.Vehicles.Should().ContainSingle().Which.Make.Should().Be("TestMake");
    }

    [Fact]
    public async Task GetDriver_ShouldReturnNotFound_WhenDriverIsNotActive()
    {
        await SeedCatalogAsync();
        using var client = factory.CreateClient();

        using var scope = factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var vettingId = await db.Drivers
            .Where(d => d.DisplayName == "Test Vetting Driver")
            .Select(d => d.Id)
            .FirstAsync();

        // A driver under vetting must not be addressable, and the 404 must not
        // distinguish "exists but hidden" from "never existed".
        var response = await client.GetAsync($"/api/v1/drivers/{vettingId}");
        response.StatusCode.Should().Be(HttpStatusCode.NotFound);
    }

    [Fact]
    public async Task GetDriver_ShouldReturnNotFound_WhenDriverIsUnknown()
    {
        using var client = factory.CreateClient();

        var response = await client.GetAsync("/api/v1/drivers/999999999");
        response.StatusCode.Should().Be(HttpStatusCode.NotFound);
    }

    [Fact]
    public async Task GetDriver_ShouldNotExposeInternalFields()
    {
        await SeedCatalogAsync();
        using var client = factory.CreateClient();
        var id = await ActiveDriverIdAsync();

        var json = await client.GetStringAsync($"/api/v1/drivers/{id}");

        json.Should().NotContain(ActiveDriverPlate);
        json.Should().NotContain(ActiveDriverTelegramChatId.ToString());
        json.Should().NotContainAny("plate", "telegramChatId", "commissionPctOverride", "userId", "status");
    }

    [Fact]
    public async Task ListDrivers_ShouldNotExposeInternalFields()
    {
        await SeedCatalogAsync();
        using var client = factory.CreateClient();

        var json = await client.GetStringAsync("/api/v1/drivers");

        json.Should().NotContain(ActiveDriverPlate);
        json.Should().NotContain(ActiveDriverTelegramChatId.ToString());
        json.Should().NotContainAny("plate", "telegramChatId", "commissionPctOverride", "userId", "status");
    }

    private async Task<long> ActiveDriverIdAsync()
    {
        using var scope = factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        return await db.Drivers
            .Where(d => d.DisplayName == "Test Active Driver")
            .Select(d => d.Id)
            .FirstAsync();
    }

    /// <summary>
    /// Seeds one active and one retired add-on. Other suites in the collection may
    /// add their own, so assertions match these codes rather than the whole list.
    /// </summary>
    private async Task SeedAddOnsAsync()
    {
        using var scope = factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        if (await db.AddOns.AnyAsync(a => a.Code == ActiveAddOnCode))
        {
            return;
        }

        db.AddRange(
            new AddOn
            {
                Code = ActiveAddOnCode,
                NameEn = "Test Child Seat",
                PriceTetri = 2550,
                Active = true,
            },
            new AddOn
            {
                Code = RetiredAddOnCode,
                NameEn = "Test Retired Extra",
                PriceTetri = 1000,
                Active = false,
            });
        await db.SaveChangesAsync();
    }

    /// <summary>
    /// Seeds one catalog graph shared by the tests in this class. The factory (and
    /// database) is shared across the collection, so seeding is skipped once present.
    /// </summary>
    private async Task SeedCatalogAsync()
    {
        using var scope = factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        if (await db.RouteProducts.AnyAsync(r => r.Slug == PublishedRouteSlug))
        {
            return;
        }

        var departure = new Place
        {
            Slug = "test-capital",
            NameEn = "Test Capital",
            Region = "Test Region",
            Tags = ["test-city"],
        };
        var fortress = new Place
        {
            Slug = "test-fortress",
            NameEn = "Test Fortress",
            Region = "Test Region",
            Tags = ["history"],
        };
        var mountainTown = new Place
        {
            Slug = "test-mountain-town",
            NameEn = "Test Mountain Town",
            Region = "Test Region",
            OpenMonthFrom = 4,
            OpenMonthTo = 10,
        };

        var classes = await db.VehicleClasses.OrderBy(c => c.Id).ToListAsync();
        var published = new RouteProduct
        {
            Slug = PublishedRouteSlug,
            TitleEn = "Test Mountain Day Trip",
            SummaryEn = "A full-day test itinerary.",
            Type = RouteType.DayTrip,
            DurationHours = 10,
            ActiveMonthFrom = 4,
            ActiveMonthTo = 10,
            DeparturePlace = departure,
            Published = true,
            // Reverse order on purpose: the API must sort, not rely on insertion order.
            Stops =
            [
                new RouteStop { Order = 2, Place = mountainTown, StayMinutes = 120, NoteEn = "Test lunch stop." },
                new RouteStop { Order = 1, Place = fortress, StayMinutes = 30 },
            ],
            // 125.50 / 175.50 / 225.50 GEL across the three seeded classes.
            Prices = classes
                .Select((c, i) => new PriceMatrixEntry { VehicleClassId = c.Id, PriceTetri = 12550 + i * 5000 })
                .ToList(),
        };
        var unpublished = new RouteProduct
        {
            Slug = UnpublishedRouteSlug,
            TitleEn = "Test Draft Transfer",
            SummaryEn = "Not published yet.",
            Type = RouteType.Transfer,
            DurationHours = 1,
            DeparturePlace = departure,
            Published = false,
        };

        var activeDriver = new Driver
        {
            DisplayName = "Test Active Driver",
            BioEn = "Test bio.",
            Languages = ["en", "ka"],
            Photo = "drivers/catalog-test.webp",
            Status = DriverStatus.Active,
            TelegramChatId = ActiveDriverTelegramChatId,
            CommissionPctOverride = 15.5m,
            Vehicles =
            [
                new Vehicle
                {
                    VehicleClassId = classes[0].Id,
                    Make = "TestMake",
                    Model = "TestModel",
                    Year = 2020,
                    Plate = ActiveDriverPlate,
                    Seats = 4,
                },
            ],
        };
        var vettingDriver = new Driver { DisplayName = "Test Vetting Driver", Status = DriverStatus.Vetting };

        db.AddRange(published, unpublished, activeDriver, vettingDriver);
        await db.SaveChangesAsync();
    }
}
