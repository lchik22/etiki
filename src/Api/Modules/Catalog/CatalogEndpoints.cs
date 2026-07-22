using System.Globalization;
using System.Linq.Expressions;
using Api.Domain;
using Api.Infrastructure;
using Microsoft.EntityFrameworkCore;

namespace Api.Modules.Catalog;

public record RoutePriceResponse(
    string VehicleClassCode,
    string VehicleClassNameEn,
    int MinPax,
    int MaxPax,
    int PriceTetri,
    string PriceGel);

public record RouteSummaryResponse(
    string Slug,
    string TitleEn,
    string SummaryEn,
    string Type,
    decimal DurationHours,
    int? ActiveMonthFrom,
    int? ActiveMonthTo,
    string DeparturePlaceNameEn,
    int? PriceFromTetri,
    string? PriceFromGel);

public record PlaceResponse(
    string Slug,
    string NameEn,
    string Region,
    double? Lat,
    double? Lng,
    string[] Tags,
    int? OpenMonthFrom,
    int? OpenMonthTo,
    string? HoursNote,
    bool FourWdRequired,
    string? DescriptionEn,
    string[] Photos);

public record RouteStopResponse(int Order, int StayMinutes, string? NoteEn, PlaceResponse Place);

public record PublicReviewResponse(int Rating, string Text, DateTime SubmittedAtUtc);

public record ReviewSummaryResponse(int ReviewCount, decimal? AverageRating);

public record RouteDetailResponse(
    string Slug,
    string TitleEn,
    string SummaryEn,
    string Type,
    decimal DurationHours,
    int? ActiveMonthFrom,
    int? ActiveMonthTo,
    PlaceResponse DeparturePlace,
    IReadOnlyList<RouteStopResponse> Stops,
    IReadOnlyList<RoutePriceResponse> Prices,
    ReviewSummaryResponse ReviewSummary,
    IReadOnlyList<PublicReviewResponse> Reviews);

public record AddOnResponse(string Code, string NameEn, int PriceTetri, string PriceGel);

public record FxRateResponse(string CurrencyCode, decimal GelPerUnit);

public record FxRatesResponse(DateOnly? RateDate, IReadOnlyList<FxRateResponse> Rates);

public record PublicVehicleResponse(
    string VehicleClassCode,
    string VehicleClassNameEn,
    string Make,
    string Model,
    int Year,
    int Seats,
    string[] Photos);

public record PublicDriverResponse(
    long Id,
    string DisplayName,
    string? BioEn,
    string[] Languages,
    string? Photo,
    IReadOnlyList<PublicVehicleResponse> Vehicles);

public record PublicDriverDetailResponse(
    long Id,
    string DisplayName,
    string? BioEn,
    string[] Languages,
    string? Photo,
    IReadOnlyList<PublicVehicleResponse> Vehicles,
    ReviewSummaryResponse ReviewSummary,
    IReadOnlyList<PublicReviewResponse> Reviews);

public static class CatalogEndpoints
{
    public static IEndpointRouteBuilder MapCatalogEndpoints(this IEndpointRouteBuilder app)
    {
        var group = app.MapGroup("/api/v1");

        group.MapGet("/routes", ListRoutes);
        group.MapGet("/routes/{slug}", GetRoute);
        group.MapGet("/addons", ListAddOns);
        group.MapGet("/fx-rates", GetLatestFxRates);
        group.MapGet("/drivers", ListDrivers);
        group.MapGet("/drivers/{id:long}", GetDriver);

        return app;
    }

    private static async Task<IResult> GetLatestFxRates(
        AppDbContext db,
        CancellationToken cancellationToken)
    {
        var latestDate = await db.FxRates
            .AsNoTracking()
            .Where(rate =>
                rate.CurrencyCode == "USD" &&
                db.FxRates.Any(other =>
                    other.RateDate == rate.RateDate && other.CurrencyCode == "EUR"))
            .MaxAsync(rate => (DateOnly?)rate.RateDate, cancellationToken);

        if (latestDate is null)
        {
            return TypedResults.Ok(new FxRatesResponse(null, []));
        }

        var rates = await db.FxRates
            .AsNoTracking()
            .Where(rate =>
                rate.RateDate == latestDate &&
                (rate.CurrencyCode == "USD" || rate.CurrencyCode == "EUR"))
            .OrderBy(rate => rate.CurrencyCode)
            .Select(rate => new FxRateResponse(rate.CurrencyCode, rate.GelPerUnit))
            .ToListAsync(cancellationToken);

        return TypedResults.Ok(new FxRatesResponse(latestDate, rates));
    }

    private static async Task<IResult> ListAddOns(AppDbContext db, CancellationToken cancellationToken)
    {
        var addOns = await db.AddOns
            .AsNoTracking()
            .Where(a => a.Active)
            .OrderBy(a => a.NameEn)
            .Select(a => new { a.Code, a.NameEn, a.PriceTetri })
            .ToListAsync(cancellationToken);

        var response = addOns
            .Select(a => new AddOnResponse(a.Code, a.NameEn, a.PriceTetri, FormatGel(a.PriceTetri)))
            .ToList();

        return TypedResults.Ok(response);
    }

    /// <summary>
    /// Lists published routes, optionally narrowed to a theme. A route carries a
    /// theme when its departure or any of its stops is tagged with it, so themes
    /// come from the place vocabulary rather than a separate route taxonomy.
    /// </summary>
    private static async Task<IResult> ListRoutes(
        string? tag, AppDbContext db, CancellationToken cancellationToken)
    {
        var query = db.RouteProducts
            .AsNoTracking()
            .Where(r => r.Published);

        if (!string.IsNullOrWhiteSpace(tag))
        {
            query = query.Where(r =>
                r.DeparturePlace.Tags.Contains(tag) ||
                r.Stops.Any(s => s.Place.Tags.Contains(tag)));
        }

        var routes = await query
            .OrderBy(r => r.TitleEn)
            .Select(r => new
            {
                r.Slug,
                r.TitleEn,
                r.SummaryEn,
                r.Type,
                r.DurationHours,
                r.ActiveMonthFrom,
                r.ActiveMonthTo,
                DeparturePlaceNameEn = r.DeparturePlace.NameEn,
                PriceFromTetri = r.Prices.Min(p => (int?)p.PriceTetri),
            })
            .ToListAsync(cancellationToken);

        var response = routes
            .Select(r => new RouteSummaryResponse(
                r.Slug,
                r.TitleEn,
                r.SummaryEn,
                TypeName(r.Type),
                r.DurationHours,
                r.ActiveMonthFrom,
                r.ActiveMonthTo,
                r.DeparturePlaceNameEn,
                r.PriceFromTetri,
                r.PriceFromTetri is { } tetri ? FormatGel(tetri) : null))
            .ToList();

        return TypedResults.Ok(response);
    }

    private static async Task<IResult> GetRoute(
        string slug, AppDbContext db, CancellationToken cancellationToken)
    {
        var route = await db.RouteProducts
            .AsNoTracking()
            .AsSplitQuery()
            .Include(r => r.DeparturePlace)
            .Include(r => r.Stops.OrderBy(s => s.Order)).ThenInclude(s => s.Place)
            .Include(r => r.Prices.OrderBy(p => p.VehicleClassId)).ThenInclude(p => p.VehicleClass)
            .SingleOrDefaultAsync(r => r.Slug == slug && r.Published, cancellationToken);
        if (route is null)
        {
            return TypedResults.NotFound();
        }

        var reviews = await db.Reviews
            .AsNoTracking()
            .Where(review =>
                review.RouteProductId == route.Id
                && review.Status == ReviewStatus.Approved)
            .OrderByDescending(review => review.SubmittedAtUtc)
            .ThenByDescending(review => review.Id)
            .Select(review => new PublicReviewResponse(
                review.Rating,
                review.Text,
                review.SubmittedAtUtc))
            .ToListAsync(cancellationToken);

        var response = new RouteDetailResponse(
            route.Slug,
            route.TitleEn,
            route.SummaryEn,
            TypeName(route.Type),
            route.DurationHours,
            route.ActiveMonthFrom,
            route.ActiveMonthTo,
            ToPlaceResponse(route.DeparturePlace),
            route.Stops
                .Select(s => new RouteStopResponse(s.Order, s.StayMinutes, s.NoteEn, ToPlaceResponse(s.Place)))
                .ToList(),
            route.Prices
                .Select(p => new RoutePriceResponse(
                    p.VehicleClass.Code,
                    p.VehicleClass.NameEn,
                    p.VehicleClass.MinPax,
                    p.VehicleClass.MaxPax,
                    p.PriceTetri,
                    FormatGel(p.PriceTetri)))
                .ToList(),
            Summarize(reviews),
            reviews);

        return TypedResults.Ok(response);
    }

    /// <summary>
    /// The only shape in which a driver is exposed publicly: display fields
    /// only. Plate, contact and dispatch data, commission, and vetting state
    /// must never appear here. Both public driver endpoints share it so the two
    /// can never drift apart.
    /// </summary>
    private static readonly Expression<Func<Driver, PublicDriverResponse>> ToPublicDriver =
        d => new PublicDriverResponse(
            d.Id,
            d.DisplayName,
            d.BioEn,
            d.Languages,
            d.Photo,
            d.Vehicles
                .OrderBy(v => v.Id)
                .Select(v => new PublicVehicleResponse(
                    v.VehicleClass.Code,
                    v.VehicleClass.NameEn,
                    v.Make,
                    v.Model,
                    v.Year,
                    v.Seats,
                    v.Photos))
                .ToList());

    private static async Task<IResult> ListDrivers(AppDbContext db, CancellationToken cancellationToken)
    {
        var drivers = await db.Drivers
            .AsNoTracking()
            .Where(d => d.Status == DriverStatus.Active)
            .OrderBy(d => d.DisplayName)
            .Select(ToPublicDriver)
            .ToListAsync(cancellationToken);

        return TypedResults.Ok(drivers);
    }

    /// <summary>
    /// A single driver's public profile. Only active drivers are addressable:
    /// applicants and suspended drivers answer 404 rather than revealing that
    /// the record exists.
    /// </summary>
    private static async Task<IResult> GetDriver(
        long id, AppDbContext db, CancellationToken cancellationToken)
    {
        var driver = await db.Drivers
            .AsNoTracking()
            .Where(d => d.Id == id && d.Status == DriverStatus.Active)
            .Select(ToPublicDriver)
            .SingleOrDefaultAsync(cancellationToken);
        if (driver is null)
        {
            return TypedResults.NotFound();
        }

        var reviews = await db.Reviews
            .AsNoTracking()
            .Where(review =>
                review.DriverId == driver.Id
                && review.Status == ReviewStatus.Approved)
            .OrderByDescending(review => review.SubmittedAtUtc)
            .ThenByDescending(review => review.Id)
            .Select(review => new PublicReviewResponse(
                review.Rating,
                review.Text,
                review.SubmittedAtUtc))
            .ToListAsync(cancellationToken);

        return TypedResults.Ok(new PublicDriverDetailResponse(
            driver.Id,
            driver.DisplayName,
            driver.BioEn,
            driver.Languages,
            driver.Photo,
            driver.Vehicles,
            Summarize(reviews),
            reviews));
    }

    private static PlaceResponse ToPlaceResponse(Place place) => new(
        place.Slug,
        place.NameEn,
        place.Region,
        place.Lat,
        place.Lng,
        place.Tags,
        place.OpenMonthFrom,
        place.OpenMonthTo,
        place.HoursNote,
        place.FourWdRequired,
        place.DescriptionEn,
        place.Photos);

    /// <summary>Public API vocabulary for route types.</summary>
    private static string TypeName(RouteType type) => type switch
    {
        RouteType.Transfer => "transfer",
        RouteType.DayTrip => "day_trip",
        _ => throw new ArgumentOutOfRangeException(nameof(type), type, null),
    };

    /// <summary>Formats integer tetri as a GEL amount with two decimals (e.g. 12550 → "125.50").</summary>
    private static string FormatGel(int tetri) =>
        (tetri / 100m).ToString("0.00", CultureInfo.InvariantCulture);

    private static ReviewSummaryResponse Summarize(IReadOnlyList<PublicReviewResponse> reviews) =>
        new(
            reviews.Count,
            reviews.Count == 0
                ? null
                : decimal.Round(reviews.Average(review => (decimal)review.Rating), 2));
}
