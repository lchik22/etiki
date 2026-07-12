using Api.Domain;
using Api.Infrastructure;
using Api.Modules.Identity;
using Microsoft.EntityFrameworkCore;

namespace Api.Modules.Catalog;

public record AdminPlaceResponse(
    long Id,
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
    string[] Photos,
    DateTime UpdatedAtUtc);

public record AdminRouteSummaryResponse(
    long Id,
    string Slug,
    string TitleEn,
    string Type,
    decimal DurationHours,
    bool Published,
    long DeparturePlaceId,
    string DeparturePlaceNameEn,
    int StopCount,
    int PriceCount);

public record AdminRouteStopResponse(
    int Order, long PlaceId, string PlaceNameEn, int StayMinutes, string? NoteEn);

public record AdminRoutePriceResponse(long VehicleClassId, string VehicleClassCode, int PriceTetri);

public record AdminRouteDetailResponse(
    long Id,
    string Slug,
    string TitleEn,
    string SummaryEn,
    string Type,
    decimal DurationHours,
    int? ActiveMonthFrom,
    int? ActiveMonthTo,
    long DeparturePlaceId,
    bool Published,
    IReadOnlyList<AdminRouteStopResponse> Stops,
    IReadOnlyList<AdminRoutePriceResponse> Prices,
    DateTime UpdatedAtUtc);

public record AdminAddOnResponse(
    long Id, string Code, string NameEn, int PriceTetri, bool Active, DateTime UpdatedAtUtc);

public record VehicleClassResponse(long Id, string Code, string NameEn, int MinPax, int MaxPax);

public record PriceMatrixCellResponse(long VehicleClassId, int PriceTetri);

public record PriceMatrixRowResponse(
    long RouteId,
    string RouteSlug,
    string TitleEn,
    bool Published,
    IReadOnlyList<PriceMatrixCellResponse> Prices);

public record PriceMatrixResponse(
    IReadOnlyList<VehicleClassResponse> VehicleClasses,
    IReadOnlyList<PriceMatrixRowResponse> Rows);

public static class AdminCatalogEndpoints
{
    public static IEndpointRouteBuilder MapAdminCatalogEndpoints(this IEndpointRouteBuilder app)
    {
        var group = app.MapGroup("/api/v1/admin/catalog").RequireAuthorization(AuthPolicies.Admin);

        group.MapGet("/places", ListPlaces);
        group.MapGet("/places/{id:long}", GetPlace);
        group.MapPost("/places", CreatePlace).WithValidation<SavePlaceRequest>();
        group.MapPut("/places/{id:long}", UpdatePlace).WithValidation<SavePlaceRequest>();
        group.MapDelete("/places/{id:long}", DeletePlace);

        group.MapGet("/routes", ListRoutes);
        group.MapGet("/routes/{id:long}", GetRoute);
        group.MapPost("/routes", CreateRoute).WithValidation<SaveRouteRequest>();
        group.MapPut("/routes/{id:long}", UpdateRoute).WithValidation<SaveRouteRequest>();
        group.MapDelete("/routes/{id:long}", DeleteRoute);
        group.MapPut("/routes/{id:long}/stops", ReplaceRouteStops)
            .WithValidation<ReplaceRouteStopsRequest>();
        group.MapPut("/routes/{id:long}/prices", ReplaceRoutePrices)
            .WithValidation<ReplaceRoutePricesRequest>();

        group.MapGet("/addons", ListAddOns);
        group.MapPost("/addons", CreateAddOn).WithValidation<SaveAddOnRequest>();
        group.MapPut("/addons/{id:long}", UpdateAddOn).WithValidation<SaveAddOnRequest>();
        group.MapDelete("/addons/{id:long}", DeleteAddOn);

        group.MapGet("/vehicle-classes", ListVehicleClasses);
        group.MapGet("/price-matrix", GetPriceMatrix);

        return app;
    }

    public static bool TryParseRouteType(string? value, out RouteType type)
    {
        type = value switch
        {
            "transfer" => RouteType.Transfer,
            "day_trip" => RouteType.DayTrip,
            _ => 0,
        };
        return type != 0;
    }

    private static string RouteTypeName(RouteType type) =>
        type == RouteType.Transfer ? "transfer" : "day_trip";

    // -- Places ------------------------------------------------------------

    private static async Task<IResult> ListPlaces(AppDbContext db, CancellationToken cancellationToken)
    {
        var places = await db.Places.AsNoTracking()
            .OrderBy(p => p.NameEn)
            .ToListAsync(cancellationToken);
        return TypedResults.Ok(places.Select(ToPlaceResponse).ToList());
    }

    private static async Task<IResult> GetPlace(long id, AppDbContext db, CancellationToken cancellationToken)
    {
        var place = await db.Places.AsNoTracking()
            .SingleOrDefaultAsync(p => p.Id == id, cancellationToken);
        return place is null ? TypedResults.NotFound() : TypedResults.Ok(ToPlaceResponse(place));
    }

    private static async Task<IResult> CreatePlace(
        SavePlaceRequest request, AppDbContext db, CancellationToken cancellationToken)
    {
        var place = new Place();
        Apply(request, place);
        db.Places.Add(place);
        try
        {
            await db.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateException ex) when (ex.IsUniqueViolation())
        {
            return SlugTaken(request.Slug);
        }

        return TypedResults.Created($"/api/v1/admin/catalog/places/{place.Id}", ToPlaceResponse(place));
    }

    private static async Task<IResult> UpdatePlace(
        long id, SavePlaceRequest request, AppDbContext db, CancellationToken cancellationToken)
    {
        var place = await db.Places.SingleOrDefaultAsync(p => p.Id == id, cancellationToken);
        if (place is null)
        {
            return TypedResults.NotFound();
        }

        Apply(request, place);
        place.UpdatedAtUtc = DateTime.UtcNow;
        try
        {
            await db.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateException ex) when (ex.IsUniqueViolation())
        {
            return SlugTaken(request.Slug);
        }

        return TypedResults.Ok(ToPlaceResponse(place));
    }

    private static async Task<IResult> DeletePlace(long id, AppDbContext db, CancellationToken cancellationToken)
    {
        var place = await db.Places.SingleOrDefaultAsync(p => p.Id == id, cancellationToken);
        if (place is null)
        {
            return TypedResults.NotFound();
        }

        db.Places.Remove(place);
        try
        {
            await db.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateException ex) when (ex.IsForeignKeyViolation())
        {
            return TypedResults.Problem(
                title: "Place is in use.",
                detail: "Remove it from routes (departure or stops) before deleting.",
                statusCode: StatusCodes.Status409Conflict);
        }

        return TypedResults.NoContent();
    }

    private static void Apply(SavePlaceRequest request, Place place)
    {
        place.Slug = request.Slug;
        place.NameEn = request.NameEn;
        place.Region = request.Region;
        place.Lat = request.Lat;
        place.Lng = request.Lng;
        place.Tags = request.Tags;
        place.OpenMonthFrom = request.OpenMonthFrom;
        place.OpenMonthTo = request.OpenMonthTo;
        place.HoursNote = request.HoursNote;
        place.FourWdRequired = request.FourWdRequired;
        place.DescriptionEn = request.DescriptionEn;
        place.Photos = request.Photos;
    }

    private static AdminPlaceResponse ToPlaceResponse(Place place) => new(
        place.Id,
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
        place.Photos,
        place.UpdatedAtUtc);

    // -- Routes ------------------------------------------------------------

    private static async Task<IResult> ListRoutes(AppDbContext db, CancellationToken cancellationToken)
    {
        var routes = await db.RouteProducts.AsNoTracking()
            .OrderBy(r => r.TitleEn)
            .Select(r => new
            {
                r.Id,
                r.Slug,
                r.TitleEn,
                r.Type,
                r.DurationHours,
                r.Published,
                r.DeparturePlaceId,
                DeparturePlaceNameEn = r.DeparturePlace.NameEn,
                StopCount = r.Stops.Count,
                PriceCount = r.Prices.Count,
            })
            .ToListAsync(cancellationToken);

        return TypedResults.Ok(routes
            .Select(r => new AdminRouteSummaryResponse(
                r.Id, r.Slug, r.TitleEn, RouteTypeName(r.Type), r.DurationHours, r.Published,
                r.DeparturePlaceId, r.DeparturePlaceNameEn, r.StopCount, r.PriceCount))
            .ToList());
    }

    private static async Task<IResult> GetRoute(long id, AppDbContext db, CancellationToken cancellationToken)
    {
        var route = await db.RouteProducts.AsNoTracking()
            .AsSplitQuery()
            .Include(r => r.Stops.OrderBy(s => s.Order)).ThenInclude(s => s.Place)
            .Include(r => r.Prices.OrderBy(p => p.VehicleClassId)).ThenInclude(p => p.VehicleClass)
            .SingleOrDefaultAsync(r => r.Id == id, cancellationToken);
        return route is null ? TypedResults.NotFound() : TypedResults.Ok(ToRouteDetail(route));
    }

    private static async Task<IResult> CreateRoute(
        SaveRouteRequest request, AppDbContext db, CancellationToken cancellationToken)
    {
        if (!await db.Places.AnyAsync(p => p.Id == request.DeparturePlaceId, cancellationToken))
        {
            return UnknownDeparturePlace(request.DeparturePlaceId);
        }

        var route = new RouteProduct();
        Apply(request, route);
        db.RouteProducts.Add(route);
        try
        {
            await db.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateException ex) when (ex.IsUniqueViolation())
        {
            return SlugTaken(request.Slug);
        }

        var created = await LoadRouteDetailAsync(db, route.Id, cancellationToken);
        return TypedResults.Created($"/api/v1/admin/catalog/routes/{route.Id}", created);
    }

    private static async Task<IResult> UpdateRoute(
        long id, SaveRouteRequest request, AppDbContext db, CancellationToken cancellationToken)
    {
        var route = await db.RouteProducts.SingleOrDefaultAsync(r => r.Id == id, cancellationToken);
        if (route is null)
        {
            return TypedResults.NotFound();
        }
        if (!await db.Places.AnyAsync(p => p.Id == request.DeparturePlaceId, cancellationToken))
        {
            return UnknownDeparturePlace(request.DeparturePlaceId);
        }

        Apply(request, route);
        route.UpdatedAtUtc = DateTime.UtcNow;
        try
        {
            await db.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateException ex) when (ex.IsUniqueViolation())
        {
            return SlugTaken(request.Slug);
        }

        return TypedResults.Ok(await LoadRouteDetailAsync(db, route.Id, cancellationToken));
    }

    private static async Task<IResult> DeleteRoute(long id, AppDbContext db, CancellationToken cancellationToken)
    {
        var route = await db.RouteProducts.SingleOrDefaultAsync(r => r.Id == id, cancellationToken);
        if (route is null)
        {
            return TypedResults.NotFound();
        }

        db.RouteProducts.Remove(route);
        await db.SaveChangesAsync(cancellationToken);
        return TypedResults.NoContent();
    }

    private static async Task<IResult> ReplaceRouteStops(
        long id, ReplaceRouteStopsRequest request, AppDbContext db, CancellationToken cancellationToken)
    {
        var route = await db.RouteProducts
            .Include(r => r.Stops)
            .SingleOrDefaultAsync(r => r.Id == id, cancellationToken);
        if (route is null)
        {
            return TypedResults.NotFound();
        }

        var placeIds = request.Stops.Select(s => s.PlaceId).Distinct().ToArray();
        var known = await db.Places
            .Where(p => placeIds.Contains(p.Id))
            .Select(p => p.Id)
            .ToListAsync(cancellationToken);
        var missing = placeIds.Except(known).ToArray();
        if (missing.Length > 0)
        {
            return TypedResults.Problem(
                title: "Unknown place.",
                detail: $"No place with id(s): {string.Join(", ", missing)}.",
                statusCode: StatusCodes.Status400BadRequest);
        }

        // Two saves under one transaction: clearing first keeps the per-route
        // stop-order uniqueness constraint out of the way while renumbering.
        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
        db.RouteStops.RemoveRange(route.Stops);
        await db.SaveChangesAsync(cancellationToken);

        route.Stops = request.Stops
            .Select((stop, index) => new RouteStop
            {
                RouteProductId = route.Id,
                Order = index + 1,
                PlaceId = stop.PlaceId,
                StayMinutes = stop.StayMinutes,
                NoteEn = stop.NoteEn,
            })
            .ToList();
        route.UpdatedAtUtc = DateTime.UtcNow;
        await db.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);

        return TypedResults.Ok(await LoadRouteDetailAsync(db, route.Id, cancellationToken));
    }

    private static async Task<IResult> ReplaceRoutePrices(
        long id, ReplaceRoutePricesRequest request, AppDbContext db, CancellationToken cancellationToken)
    {
        var route = await db.RouteProducts
            .Include(r => r.Prices)
            .SingleOrDefaultAsync(r => r.Id == id, cancellationToken);
        if (route is null)
        {
            return TypedResults.NotFound();
        }

        var classIds = request.Prices.Select(p => p.VehicleClassId).ToArray();
        var known = await db.VehicleClasses
            .Where(c => classIds.Contains(c.Id))
            .Select(c => c.Id)
            .ToListAsync(cancellationToken);
        var missing = classIds.Except(known).ToArray();
        if (missing.Length > 0)
        {
            return TypedResults.Problem(
                title: "Unknown vehicle class.",
                detail: $"No vehicle class with id(s): {string.Join(", ", missing)}.",
                statusCode: StatusCodes.Status400BadRequest);
        }

        // Rows are updated in place so a price change is one audited update,
        // not a delete/insert pair.
        foreach (var existing in route.Prices.ToList())
        {
            var incoming = request.Prices.FirstOrDefault(p => p.VehicleClassId == existing.VehicleClassId);
            if (incoming is null)
            {
                db.PriceMatrixEntries.Remove(existing);
            }
            else
            {
                existing.PriceTetri = incoming.PriceTetri;
            }
        }
        foreach (var incoming in request.Prices)
        {
            if (route.Prices.All(p => p.VehicleClassId != incoming.VehicleClassId))
            {
                route.Prices.Add(new PriceMatrixEntry
                {
                    RouteProductId = route.Id,
                    VehicleClassId = incoming.VehicleClassId,
                    PriceTetri = incoming.PriceTetri,
                });
            }
        }

        route.UpdatedAtUtc = DateTime.UtcNow;
        await db.SaveChangesAsync(cancellationToken);

        return TypedResults.Ok(await LoadRouteDetailAsync(db, route.Id, cancellationToken));
    }

    private static void Apply(SaveRouteRequest request, RouteProduct route)
    {
        TryParseRouteType(request.Type, out var type);
        route.Slug = request.Slug;
        route.TitleEn = request.TitleEn;
        route.SummaryEn = request.SummaryEn;
        route.Type = type;
        route.DurationHours = request.DurationHours;
        route.ActiveMonthFrom = request.ActiveMonthFrom;
        route.ActiveMonthTo = request.ActiveMonthTo;
        route.DeparturePlaceId = request.DeparturePlaceId;
        route.Published = request.Published;
    }

    private static async Task<AdminRouteDetailResponse> LoadRouteDetailAsync(
        AppDbContext db, long id, CancellationToken cancellationToken)
    {
        var route = await db.RouteProducts.AsNoTracking()
            .AsSplitQuery()
            .Include(r => r.Stops.OrderBy(s => s.Order)).ThenInclude(s => s.Place)
            .Include(r => r.Prices.OrderBy(p => p.VehicleClassId)).ThenInclude(p => p.VehicleClass)
            .SingleAsync(r => r.Id == id, cancellationToken);
        return ToRouteDetail(route);
    }

    private static AdminRouteDetailResponse ToRouteDetail(RouteProduct route) => new(
        route.Id,
        route.Slug,
        route.TitleEn,
        route.SummaryEn,
        RouteTypeName(route.Type),
        route.DurationHours,
        route.ActiveMonthFrom,
        route.ActiveMonthTo,
        route.DeparturePlaceId,
        route.Published,
        route.Stops
            .Select(s => new AdminRouteStopResponse(s.Order, s.PlaceId, s.Place.NameEn, s.StayMinutes, s.NoteEn))
            .ToList(),
        route.Prices
            .Select(p => new AdminRoutePriceResponse(p.VehicleClassId, p.VehicleClass.Code, p.PriceTetri))
            .ToList(),
        route.UpdatedAtUtc);

    // -- Add-ons -----------------------------------------------------------

    private static async Task<IResult> ListAddOns(AppDbContext db, CancellationToken cancellationToken)
    {
        var addOns = await db.AddOns.AsNoTracking()
            .OrderBy(a => a.Code)
            .ToListAsync(cancellationToken);
        return TypedResults.Ok(addOns.Select(ToAddOnResponse).ToList());
    }

    private static async Task<IResult> CreateAddOn(
        SaveAddOnRequest request, AppDbContext db, CancellationToken cancellationToken)
    {
        var addOn = new AddOn();
        Apply(request, addOn);
        db.AddOns.Add(addOn);
        try
        {
            await db.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateException ex) when (ex.IsUniqueViolation())
        {
            return CodeTaken(request.Code);
        }

        return TypedResults.Created($"/api/v1/admin/catalog/addons/{addOn.Id}", ToAddOnResponse(addOn));
    }

    private static async Task<IResult> UpdateAddOn(
        long id, SaveAddOnRequest request, AppDbContext db, CancellationToken cancellationToken)
    {
        var addOn = await db.AddOns.SingleOrDefaultAsync(a => a.Id == id, cancellationToken);
        if (addOn is null)
        {
            return TypedResults.NotFound();
        }

        Apply(request, addOn);
        addOn.UpdatedAtUtc = DateTime.UtcNow;
        try
        {
            await db.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateException ex) when (ex.IsUniqueViolation())
        {
            return CodeTaken(request.Code);
        }

        return TypedResults.Ok(ToAddOnResponse(addOn));
    }

    private static async Task<IResult> DeleteAddOn(long id, AppDbContext db, CancellationToken cancellationToken)
    {
        var addOn = await db.AddOns.SingleOrDefaultAsync(a => a.Id == id, cancellationToken);
        if (addOn is null)
        {
            return TypedResults.NotFound();
        }

        db.AddOns.Remove(addOn);
        await db.SaveChangesAsync(cancellationToken);
        return TypedResults.NoContent();
    }

    private static void Apply(SaveAddOnRequest request, AddOn addOn)
    {
        addOn.Code = request.Code;
        addOn.NameEn = request.NameEn;
        addOn.PriceTetri = request.PriceTetri;
        addOn.Active = request.Active;
    }

    private static AdminAddOnResponse ToAddOnResponse(AddOn addOn) =>
        new(addOn.Id, addOn.Code, addOn.NameEn, addOn.PriceTetri, addOn.Active, addOn.UpdatedAtUtc);

    // -- Reference data ------------------------------------------------------

    private static async Task<IResult> ListVehicleClasses(AppDbContext db, CancellationToken cancellationToken)
    {
        var classes = await db.VehicleClasses.AsNoTracking()
            .OrderBy(c => c.Id)
            .Select(c => new VehicleClassResponse(c.Id, c.Code, c.NameEn, c.MinPax, c.MaxPax))
            .ToListAsync(cancellationToken);
        return TypedResults.Ok(classes);
    }

    private static async Task<IResult> GetPriceMatrix(AppDbContext db, CancellationToken cancellationToken)
    {
        var classes = await db.VehicleClasses.AsNoTracking()
            .OrderBy(c => c.Id)
            .Select(c => new VehicleClassResponse(c.Id, c.Code, c.NameEn, c.MinPax, c.MaxPax))
            .ToListAsync(cancellationToken);

        var rows = await db.RouteProducts.AsNoTracking()
            .OrderBy(r => r.TitleEn)
            .Select(r => new PriceMatrixRowResponse(
                r.Id,
                r.Slug,
                r.TitleEn,
                r.Published,
                r.Prices
                    .OrderBy(p => p.VehicleClassId)
                    .Select(p => new PriceMatrixCellResponse(p.VehicleClassId, p.PriceTetri))
                    .ToList()))
            .ToListAsync(cancellationToken);

        return TypedResults.Ok(new PriceMatrixResponse(classes, rows));
    }

    // -- Shared problem responses -------------------------------------------

    private static IResult SlugTaken(string slug) => TypedResults.Problem(
        title: "Slug already in use.",
        detail: $"'{slug}' is taken by another record.",
        statusCode: StatusCodes.Status409Conflict);

    private static IResult CodeTaken(string code) => TypedResults.Problem(
        title: "Code already in use.",
        detail: $"'{code}' is taken by another record.",
        statusCode: StatusCodes.Status409Conflict);

    private static IResult UnknownDeparturePlace(long id) => TypedResults.Problem(
        title: "Unknown departure place.",
        detail: $"No place with id {id}.",
        statusCode: StatusCodes.Status400BadRequest);
}
