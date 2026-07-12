using System.Globalization;
using System.Text.RegularExpressions;
using Api.Domain;
using Api.Infrastructure;
using Microsoft.EntityFrameworkCore;

namespace Api.Modules.Catalog.Import;

/// <summary>Raw contents of the seed files; a null file is simply not part of the run.</summary>
public record ImportFiles(
    string? Places,
    string? DriveTimes,
    string? Routes,
    string? RouteStops,
    string? PriceMatrix,
    string? AddOns)
{
    public bool IsEmpty =>
        Places is null && DriveTimes is null && Routes is null
        && RouteStops is null && PriceMatrix is null && AddOns is null;
}

public record ImportFileReport(
    string File, int Created, int Updated, int Unchanged, int Deleted, IReadOnlyList<string> Errors);

public record ImportReport(bool Applied, IReadOnlyList<ImportFileReport> Files)
{
    public bool HasErrors => Files.Any(f => f.Errors.Count > 0);
}

/// <summary>
/// Idempotent catalog seeding from CSV files: every record is upserted by its
/// natural key (slug, code, or key pair), so re-running the same files changes
/// nothing. Validation covers all files first; nothing is written unless every
/// provided file is valid.
/// </summary>
public sealed partial class CatalogImporter(AppDbContext db)
{
    [GeneratedRegex("^[a-z0-9]+(?:-[a-z0-9]+)*$")]
    private static partial Regex SlugPattern();

    [GeneratedRegex("^[a-z0-9]+(?:[_-][a-z0-9]+)*$")]
    private static partial Regex CodePattern();

    private sealed record PlaceRow(
        int Line, string Slug, string NameEn, string Region, double? Lat, double? Lng,
        string[] Tags, int? OpenFrom, int? OpenTo, string? HoursNote, bool FourWd,
        string? Description, string[] Photos);

    private sealed record DriveTimeRow(int Line, string FromSlug, string ToSlug, int Minutes, int Km);

    private sealed record RouteRow(
        int Line, string Slug, string TitleEn, string SummaryEn, RouteType Type,
        decimal DurationHours, int? ActiveFrom, int? ActiveTo, string DepartureSlug, bool Published);

    private sealed record StopRow(
        int Line, string RouteSlug, int Order, string PlaceSlug, int StayMinutes, string? NoteEn);

    private sealed record PriceRow(int Line, string RouteSlug, string ClassCode, int PriceTetri);

    private sealed record AddOnRow(int Line, string Code, string NameEn, int PriceTetri, bool Active);

    private sealed class Tally
    {
        public int Created;
        public int Updated;
        public int Unchanged;
        public int Deleted;
        public readonly List<string> Errors = [];
    }

    public async Task<ImportReport> ImportAsync(
        ImportFiles files, bool dryRun, CancellationToken cancellationToken)
    {
        var tallies = new Dictionary<string, Tally>();
        Tally TallyFor(string file) => tallies.TryGetValue(file, out var t)
            ? t
            : tallies[file] = new Tally();

        var places = ParseFile(files.Places, "places.csv", TallyFor, PlaceColumns, ParsePlaceRow);
        var driveTimes = ParseFile(files.DriveTimes, "drive_times.csv", TallyFor, DriveTimeColumns, ParseDriveTimeRow);
        var routes = ParseFile(files.Routes, "routes.csv", TallyFor, RouteColumns, ParseRouteRow);
        var stops = ParseFile(files.RouteStops, "route_stops.csv", TallyFor, StopColumns, ParseStopRow);
        var prices = ParseFile(files.PriceMatrix, "price_matrix.csv", TallyFor, PriceColumns, ParsePriceRow);
        var addOns = ParseFile(files.AddOns, "addons.csv", TallyFor, AddOnColumns, ParseAddOnRow);

        RejectDuplicates(places, r => r.Slug, "slug", TallyFor("places.csv"));
        RejectDuplicates(driveTimes, r => $"{r.FromSlug} → {r.ToSlug}", "pair", TallyFor("drive_times.csv"));
        RejectDuplicates(routes, r => r.Slug, "slug", TallyFor("routes.csv"));
        RejectDuplicates(stops, r => $"{r.RouteSlug} #{r.Order}", "route/order", TallyFor("route_stops.csv"));
        RejectDuplicates(prices, r => $"{r.RouteSlug} / {r.ClassCode}", "route/class", TallyFor("price_matrix.csv"));
        RejectDuplicates(addOns, r => r.Code, "code", TallyFor("addons.csv"));

        // References may point at rows in this run or records already imported.
        var knownPlaceSlugs = new HashSet<string>(await db.Places.Select(p => p.Slug).ToListAsync(cancellationToken));
        knownPlaceSlugs.UnionWith(places.Select(p => p.Slug));
        var knownRouteSlugs = new HashSet<string>(await db.RouteProducts.Select(r => r.Slug).ToListAsync(cancellationToken));
        knownRouteSlugs.UnionWith(routes.Select(r => r.Slug));
        var classIdsByCode = await db.VehicleClasses
            .ToDictionaryAsync(c => c.Code, c => c.Id, cancellationToken);

        ValidateReferences(
            driveTimes, routes, stops, prices, knownPlaceSlugs, knownRouteSlugs, classIdsByCode, TallyFor);

        var report = BuildReport(files, tallies, applied: false);
        if (report.HasErrors || dryRun || files.IsEmpty)
        {
            return report;
        }

        var placesBySlug = await db.Places.ToDictionaryAsync(p => p.Slug, cancellationToken);
        ApplyPlaces(places, placesBySlug, TallyFor("places.csv"));
        await ApplyDriveTimesAsync(driveTimes, placesBySlug, TallyFor("drive_times.csv"), cancellationToken);
        var routesBySlug = await db.RouteProducts
            .Include(r => r.Stops)
            .Include(r => r.Prices).ThenInclude(p => p.VehicleClass)
            .ToDictionaryAsync(r => r.Slug, cancellationToken);
        ApplyRoutes(routes, routesBySlug, placesBySlug, TallyFor("routes.csv"));
        ApplyStops(stops, routesBySlug, placesBySlug, TallyFor("route_stops.csv"));
        ApplyPrices(prices, routesBySlug, classIdsByCode, TallyFor("price_matrix.csv"));
        await ApplyAddOnsAsync(addOns, TallyFor("addons.csv"), cancellationToken);

        await db.SaveChangesAsync(cancellationToken);
        return BuildReport(files, tallies, applied: true);
    }

    private static ImportReport BuildReport(
        ImportFiles files, Dictionary<string, Tally> tallies, bool applied)
    {
        var provided = new (string Name, string? Content)[]
        {
            ("places.csv", files.Places),
            ("drive_times.csv", files.DriveTimes),
            ("routes.csv", files.Routes),
            ("route_stops.csv", files.RouteStops),
            ("price_matrix.csv", files.PriceMatrix),
            ("addons.csv", files.AddOns),
        };
        var reports = provided
            .Where(f => f.Content is not null)
            .Select(f =>
            {
                var tally = tallies.TryGetValue(f.Name, out var t) ? t : new Tally();
                return new ImportFileReport(
                    f.Name, tally.Created, tally.Updated, tally.Unchanged, tally.Deleted, tally.Errors);
            })
            .ToList();
        return new ImportReport(applied, reports);
    }

    // -- Parsing ---------------------------------------------------------------

    private static readonly string[] PlaceColumns =
    [
        "slug", "name_en", "region", "lat", "lng", "tags", "open_month_from", "open_month_to",
        "hours_note", "four_wd", "description_en", "image_files",
    ];

    private static readonly string[] DriveTimeColumns = ["from_slug", "to_slug", "minutes", "km"];

    private static readonly string[] RouteColumns =
    [
        "slug", "title_en", "summary_en", "type", "duration_hours", "active_month_from",
        "active_month_to", "departure_place_slug", "published",
    ];

    private static readonly string[] StopColumns =
        ["route_slug", "order", "place_slug", "stay_minutes", "note_en"];

    private static readonly string[] PriceColumns = ["route_slug", "vehicle_class", "price_gel"];

    private static readonly string[] AddOnColumns = ["code", "name_en", "price_gel", "active"];

    private static List<T> ParseFile<T>(
        string? content,
        string fileName,
        Func<string, Tally> tallyFor,
        string[] columns,
        Func<CsvRow, List<string>, T?> parseRow)
        where T : class
    {
        if (content is null)
        {
            return [];
        }

        var tally = tallyFor(fileName);
        IReadOnlyList<CsvRow> rows;
        try
        {
            rows = Csv.Parse(content, columns);
        }
        catch (CsvFormatException ex)
        {
            tally.Errors.Add(ex.Message);
            return [];
        }

        var parsed = new List<T>(rows.Count);
        foreach (var row in rows)
        {
            var errors = new List<string>();
            var item = parseRow(row, errors);
            tally.Errors.AddRange(errors.Select(e => $"line {row.LineNumber}: {e}"));
            if (item is not null && errors.Count == 0)
            {
                parsed.Add(item);
            }
        }

        return parsed;
    }

    private static void RejectDuplicates<T>(
        List<T> rows, Func<T, string> key, string keyName, Tally tally)
    {
        foreach (var group in rows.GroupBy(key).Where(g => g.Count() > 1))
        {
            tally.Errors.Add($"duplicate {keyName} '{group.Key}' appears {group.Count()} times");
        }
    }

    private PlaceRow? ParsePlaceRow(CsvRow row, List<string> errors)
    {
        var slug = RequireSlug(row.Get("slug"), errors);
        var name = Require(row.Get("name_en"), "name_en", 256, errors);
        var region = Require(row.Get("region"), "region", 128, errors);
        var lat = OptionalDouble(row.Get("lat"), "lat", -90, 90, errors);
        var lng = OptionalDouble(row.Get("lng"), "lng", -180, 180, errors);
        var openFrom = OptionalMonth(row.Get("open_month_from"), "open_month_from", errors);
        var openTo = OptionalMonth(row.Get("open_month_to"), "open_month_to", errors);
        var hoursNote = OptionalText(row.Get("hours_note"), "hours_note", 512, errors);
        var fourWd = Flag(row.Get("four_wd"), "four_wd", errors);
        var description = OptionalText(row.Get("description_en"), "description_en", 8000, errors);
        var tags = PipeList(row.Get("tags"), "tags", 64, errors);
        var photos = PipeList(row.Get("image_files"), "image_files", 256, errors);
        return errors.Count > 0
            ? null
            : new PlaceRow(row.LineNumber, slug!, name!, region!, lat, lng, tags, openFrom,
                openTo, hoursNote, fourWd, description, photos);
    }

    private DriveTimeRow? ParseDriveTimeRow(CsvRow row, List<string> errors)
    {
        var from = RequireSlug(row.Get("from_slug"), errors, "from_slug");
        var to = RequireSlug(row.Get("to_slug"), errors, "to_slug");
        var minutes = RequireInt(row.Get("minutes"), "minutes", 1, 24 * 60, errors);
        var km = RequireInt(row.Get("km"), "km", 1, 5000, errors);
        if (from is not null && from == to)
        {
            errors.Add("from_slug and to_slug must differ");
        }
        return errors.Count > 0
            ? null
            : new DriveTimeRow(row.LineNumber, from!, to!, minutes, km);
    }

    private RouteRow? ParseRouteRow(CsvRow row, List<string> errors)
    {
        var slug = RequireSlug(row.Get("slug"), errors);
        var title = Require(row.Get("title_en"), "title_en", 256, errors);
        var summary = Require(row.Get("summary_en"), "summary_en", 2048, errors);
        if (!AdminCatalogEndpoints.TryParseRouteType(row.Get("type"), out var type))
        {
            errors.Add("type must be 'transfer' or 'day_trip'");
        }
        var duration = RequireDecimal(row.Get("duration_hours"), "duration_hours", errors);
        if (duration is <= 0 or > 168)
        {
            errors.Add("duration_hours must be between 0 and 168");
        }
        var activeFrom = OptionalMonth(row.Get("active_month_from"), "active_month_from", errors);
        var activeTo = OptionalMonth(row.Get("active_month_to"), "active_month_to", errors);
        var departure = RequireSlug(row.Get("departure_place_slug"), errors, "departure_place_slug");
        var published = Flag(row.Get("published"), "published", errors);
        return errors.Count > 0
            ? null
            : new RouteRow(row.LineNumber, slug!, title!, summary!, type, duration ?? 0,
                activeFrom, activeTo, departure!, published);
    }

    private StopRow? ParseStopRow(CsvRow row, List<string> errors)
    {
        var routeSlug = RequireSlug(row.Get("route_slug"), errors, "route_slug");
        var order = RequireInt(row.Get("order"), "order", 1, 1000, errors);
        var placeSlug = RequireSlug(row.Get("place_slug"), errors, "place_slug");
        var stay = RequireInt(row.Get("stay_minutes"), "stay_minutes", 0, 1440, errors);
        var note = OptionalText(row.Get("note_en"), "note_en", 512, errors);
        return errors.Count > 0
            ? null
            : new StopRow(row.LineNumber, routeSlug!, order, placeSlug!, stay, note);
    }

    private PriceRow? ParsePriceRow(CsvRow row, List<string> errors)
    {
        var routeSlug = RequireSlug(row.Get("route_slug"), errors, "route_slug");
        var classCode = row.Get("vehicle_class");
        if (classCode.Length == 0)
        {
            errors.Add("vehicle_class is required");
        }
        var tetri = GelToTetri(row.Get("price_gel"), "price_gel", errors);
        return errors.Count > 0
            ? null
            : new PriceRow(row.LineNumber, routeSlug!, classCode, tetri);
    }

    private AddOnRow? ParseAddOnRow(CsvRow row, List<string> errors)
    {
        var code = row.Get("code");
        if (code.Length == 0 || code.Length > 64 || !CodePattern().IsMatch(code))
        {
            errors.Add("code must be lowercase words separated by single hyphens or underscores");
        }
        var name = Require(row.Get("name_en"), "name_en", 256, errors);
        var tetri = GelToTetri(row.Get("price_gel"), "price_gel", errors, allowZero: true);
        var active = Flag(row.Get("active"), "active", errors);
        return errors.Count > 0
            ? null
            : new AddOnRow(row.LineNumber, code, name!, tetri, active);
    }

    private void ValidateReferences(
        List<DriveTimeRow> driveTimes,
        List<RouteRow> routes,
        List<StopRow> stops,
        List<PriceRow> prices,
        HashSet<string> knownPlaceSlugs,
        HashSet<string> knownRouteSlugs,
        Dictionary<string, long> classIdsByCode,
        Func<string, Tally> tallyFor)
    {
        foreach (var row in driveTimes)
        {
            foreach (var slug in new[] { row.FromSlug, row.ToSlug }.Where(s => !knownPlaceSlugs.Contains(s)))
            {
                tallyFor("drive_times.csv").Errors.Add($"line {row.Line}: unknown place '{slug}'");
            }
        }
        foreach (var row in routes.Where(r => !knownPlaceSlugs.Contains(r.DepartureSlug)))
        {
            tallyFor("routes.csv").Errors.Add(
                $"line {row.Line}: unknown departure place '{row.DepartureSlug}'");
        }
        foreach (var row in stops)
        {
            if (!knownRouteSlugs.Contains(row.RouteSlug))
            {
                tallyFor("route_stops.csv").Errors.Add($"line {row.Line}: unknown route '{row.RouteSlug}'");
            }
            if (!knownPlaceSlugs.Contains(row.PlaceSlug))
            {
                tallyFor("route_stops.csv").Errors.Add($"line {row.Line}: unknown place '{row.PlaceSlug}'");
            }
        }
        foreach (var row in prices)
        {
            if (!knownRouteSlugs.Contains(row.RouteSlug))
            {
                tallyFor("price_matrix.csv").Errors.Add($"line {row.Line}: unknown route '{row.RouteSlug}'");
            }
            if (!classIdsByCode.ContainsKey(row.ClassCode))
            {
                tallyFor("price_matrix.csv").Errors.Add(
                    $"line {row.Line}: unknown vehicle class '{row.ClassCode}' "
                    + $"(expected one of: {string.Join(", ", classIdsByCode.Keys.Order())})");
            }
        }
    }

    // -- Applying ----------------------------------------------------------------

    private void ApplyPlaces(List<PlaceRow> rows, Dictionary<string, Place> placesBySlug, Tally tally)
    {
        foreach (var row in rows)
        {
            if (placesBySlug.TryGetValue(row.Slug, out var place))
            {
                if (UpdatePlace(place, row))
                {
                    tally.Updated++;
                }
                else
                {
                    tally.Unchanged++;
                }
            }
            else
            {
                place = new Place { Slug = row.Slug };
                UpdatePlace(place, row);
                db.Places.Add(place);
                placesBySlug[row.Slug] = place;
                tally.Created++;
            }
        }
    }

    private static bool UpdatePlace(Place place, PlaceRow row)
    {
        var changed =
            place.NameEn != row.NameEn
            || place.Region != row.Region
            || place.Lat != row.Lat
            || place.Lng != row.Lng
            || !place.Tags.SequenceEqual(row.Tags)
            || place.OpenMonthFrom != row.OpenFrom
            || place.OpenMonthTo != row.OpenTo
            || place.HoursNote != row.HoursNote
            || place.FourWdRequired != row.FourWd
            || place.DescriptionEn != row.Description
            || !place.Photos.SequenceEqual(row.Photos);
        if (!changed)
        {
            return false;
        }

        place.NameEn = row.NameEn;
        place.Region = row.Region;
        place.Lat = row.Lat;
        place.Lng = row.Lng;
        place.Tags = row.Tags;
        place.OpenMonthFrom = row.OpenFrom;
        place.OpenMonthTo = row.OpenTo;
        place.HoursNote = row.HoursNote;
        place.FourWdRequired = row.FourWd;
        place.DescriptionEn = row.Description;
        place.Photos = row.Photos;
        place.UpdatedAtUtc = DateTime.UtcNow;
        return true;
    }

    private async Task ApplyDriveTimesAsync(
        List<DriveTimeRow> rows,
        Dictionary<string, Place> placesBySlug,
        Tally tally,
        CancellationToken cancellationToken)
    {
        if (rows.Count == 0)
        {
            return;
        }

        var existing = await db.PlaceDriveTimes
            .Include(d => d.FromPlace)
            .Include(d => d.ToPlace)
            .ToDictionaryAsync(d => (d.FromPlace.Slug, d.ToPlace.Slug), cancellationToken);

        foreach (var row in rows)
        {
            if (existing.TryGetValue((row.FromSlug, row.ToSlug), out var driveTime))
            {
                if (driveTime.Minutes == row.Minutes && driveTime.Km == row.Km)
                {
                    tally.Unchanged++;
                }
                else
                {
                    driveTime.Minutes = row.Minutes;
                    driveTime.Km = row.Km;
                    tally.Updated++;
                }
            }
            else
            {
                db.PlaceDriveTimes.Add(new PlaceDriveTime
                {
                    FromPlace = placesBySlug[row.FromSlug],
                    ToPlace = placesBySlug[row.ToSlug],
                    Minutes = row.Minutes,
                    Km = row.Km,
                });
                tally.Created++;
            }
        }
    }

    private void ApplyRoutes(
        List<RouteRow> rows,
        Dictionary<string, RouteProduct> routesBySlug,
        Dictionary<string, Place> placesBySlug,
        Tally tally)
    {
        foreach (var row in rows)
        {
            if (routesBySlug.TryGetValue(row.Slug, out var route))
            {
                if (UpdateRoute(route, row, placesBySlug))
                {
                    tally.Updated++;
                }
                else
                {
                    tally.Unchanged++;
                }
            }
            else
            {
                route = new RouteProduct { Slug = row.Slug };
                UpdateRoute(route, row, placesBySlug);
                db.RouteProducts.Add(route);
                routesBySlug[row.Slug] = route;
                tally.Created++;
            }
        }
    }

    private static bool UpdateRoute(
        RouteProduct route, RouteRow row, Dictionary<string, Place> placesBySlug)
    {
        var departure = placesBySlug[row.DepartureSlug];
        var changed =
            route.TitleEn != row.TitleEn
            || route.SummaryEn != row.SummaryEn
            || route.Type != row.Type
            || route.DurationHours != row.DurationHours
            || route.ActiveMonthFrom != row.ActiveFrom
            || route.ActiveMonthTo != row.ActiveTo
            || !ReferenceEquals(route.DeparturePlace, departure) && route.DeparturePlaceId != departure.Id
            || route.Published != row.Published;
        if (!changed)
        {
            return false;
        }

        route.TitleEn = row.TitleEn;
        route.SummaryEn = row.SummaryEn;
        route.Type = row.Type;
        route.DurationHours = row.DurationHours;
        route.ActiveMonthFrom = row.ActiveFrom;
        route.ActiveMonthTo = row.ActiveTo;
        route.DeparturePlace = departure;
        route.Published = row.Published;
        route.UpdatedAtUtc = DateTime.UtcNow;
        return true;
    }

    private static void ApplyStops(
        List<StopRow> rows,
        Dictionary<string, RouteProduct> routesBySlug,
        Dictionary<string, Place> placesBySlug,
        Tally tally)
    {
        // The file carries the complete ordered stop list for every route it
        // mentions; stale orders on those routes are removed.
        foreach (var group in rows.GroupBy(r => r.RouteSlug))
        {
            var route = routesBySlug[group.Key];
            var currentByOrder = route.Stops.ToDictionary(s => s.Order);
            var desiredOrders = new HashSet<int>(group.Select(r => r.Order));

            foreach (var row in group)
            {
                var place = placesBySlug[row.PlaceSlug];
                if (currentByOrder.TryGetValue(row.Order, out var stop))
                {
                    var samePlace = stop.PlaceId != 0 && stop.PlaceId == place.Id;
                    if (samePlace && stop.StayMinutes == row.StayMinutes && stop.NoteEn == row.NoteEn)
                    {
                        tally.Unchanged++;
                    }
                    else
                    {
                        stop.Place = place;
                        stop.PlaceId = place.Id;
                        stop.StayMinutes = row.StayMinutes;
                        stop.NoteEn = row.NoteEn;
                        tally.Updated++;
                    }
                }
                else
                {
                    route.Stops.Add(new RouteStop
                    {
                        Order = row.Order,
                        Place = place,
                        StayMinutes = row.StayMinutes,
                        NoteEn = row.NoteEn,
                    });
                    tally.Created++;
                }
            }

            foreach (var stale in route.Stops.Where(s => s.Id != 0 && !desiredOrders.Contains(s.Order)).ToList())
            {
                route.Stops.Remove(stale);
                tally.Deleted++;
            }
        }
    }

    private static void ApplyPrices(
        List<PriceRow> rows,
        Dictionary<string, RouteProduct> routesBySlug,
        Dictionary<string, long> classIdsByCode,
        Tally tally)
    {
        foreach (var row in rows)
        {
            var route = routesBySlug[row.RouteSlug];
            var classId = classIdsByCode[row.ClassCode];
            var entry = route.Prices.FirstOrDefault(p => p.VehicleClassId == classId);
            if (entry is null)
            {
                route.Prices.Add(new PriceMatrixEntry { VehicleClassId = classId, PriceTetri = row.PriceTetri });
                tally.Created++;
            }
            else if (entry.PriceTetri == row.PriceTetri)
            {
                tally.Unchanged++;
            }
            else
            {
                entry.PriceTetri = row.PriceTetri;
                tally.Updated++;
            }
        }
    }

    private async Task ApplyAddOnsAsync(List<AddOnRow> rows, Tally tally, CancellationToken cancellationToken)
    {
        if (rows.Count == 0)
        {
            return;
        }

        var existing = await db.AddOns.ToDictionaryAsync(a => a.Code, cancellationToken);
        foreach (var row in rows)
        {
            if (existing.TryGetValue(row.Code, out var addOn))
            {
                if (addOn.NameEn == row.NameEn && addOn.PriceTetri == row.PriceTetri && addOn.Active == row.Active)
                {
                    tally.Unchanged++;
                }
                else
                {
                    addOn.NameEn = row.NameEn;
                    addOn.PriceTetri = row.PriceTetri;
                    addOn.Active = row.Active;
                    addOn.UpdatedAtUtc = DateTime.UtcNow;
                    tally.Updated++;
                }
            }
            else
            {
                db.AddOns.Add(new AddOn
                {
                    Code = row.Code,
                    NameEn = row.NameEn,
                    PriceTetri = row.PriceTetri,
                    Active = row.Active,
                });
                tally.Created++;
            }
        }
    }

    // -- Field parsing helpers -----------------------------------------------------

    private string? RequireSlug(string value, List<string> errors, string column = "slug")
    {
        if (value.Length == 0 || value.Length > 128 || !SlugPattern().IsMatch(value))
        {
            errors.Add($"{column} must be lowercase words separated by single hyphens");
            return null;
        }
        return value;
    }

    private static string? Require(string value, string column, int maxLength, List<string> errors)
    {
        if (value.Length == 0)
        {
            errors.Add($"{column} is required");
            return null;
        }
        if (value.Length > maxLength)
        {
            errors.Add($"{column} exceeds {maxLength} characters");
            return null;
        }
        return value;
    }

    private static string? OptionalText(string value, string column, int maxLength, List<string> errors)
    {
        if (value.Length == 0)
        {
            return null;
        }
        if (value.Length > maxLength)
        {
            errors.Add($"{column} exceeds {maxLength} characters");
            return null;
        }
        return value;
    }

    private static int RequireInt(string value, string column, int min, int max, List<string> errors)
    {
        if (!int.TryParse(value, NumberStyles.Integer, CultureInfo.InvariantCulture, out var parsed)
            || parsed < min || parsed > max)
        {
            errors.Add($"{column} must be a whole number between {min} and {max}");
            return 0;
        }
        return parsed;
    }

    private static decimal? RequireDecimal(string value, string column, List<string> errors)
    {
        if (!decimal.TryParse(value, NumberStyles.Number, CultureInfo.InvariantCulture, out var parsed))
        {
            errors.Add($"{column} must be a number");
            return null;
        }
        return parsed;
    }

    private static double? OptionalDouble(
        string value, string column, double min, double max, List<string> errors)
    {
        if (value.Length == 0)
        {
            return null;
        }
        if (!double.TryParse(value, NumberStyles.Number, CultureInfo.InvariantCulture, out var parsed)
            || parsed < min || parsed > max)
        {
            errors.Add($"{column} must be a number between {min} and {max}");
            return null;
        }
        return parsed;
    }

    private static int? OptionalMonth(string value, string column, List<string> errors)
    {
        if (value.Length == 0)
        {
            return null;
        }
        if (!int.TryParse(value, out var parsed) || parsed is < 1 or > 12)
        {
            errors.Add($"{column} must be a month number from 1 to 12");
            return null;
        }
        return parsed;
    }

    private static bool Flag(string value, string column, List<string> errors)
    {
        switch (value)
        {
            case "1":
                return true;
            case "0":
                return false;
            default:
                errors.Add($"{column} must be 0 or 1");
                return false;
        }
    }

    private static string[] PipeList(string value, string column, int maxItemLength, List<string> errors)
    {
        if (value.Length == 0)
        {
            return [];
        }

        var items = value.Split('|', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries);
        if (items.Any(i => i.Length > maxItemLength))
        {
            errors.Add($"{column} items must each stay under {maxItemLength} characters");
            return [];
        }
        return items;
    }

    /// <summary>Prices are supplied as GEL decimals and stored as integer tetri.</summary>
    private static int GelToTetri(string value, string column, List<string> errors, bool allowZero = false)
    {
        if (!decimal.TryParse(value, NumberStyles.Number, CultureInfo.InvariantCulture, out var gel)
            || gel < 0 || (gel == 0 && !allowZero) || gel > 1_000_000)
        {
            errors.Add($"{column} must be a positive GEL amount");
            return 0;
        }

        var tetri = gel * 100;
        if (tetri != decimal.Truncate(tetri))
        {
            errors.Add($"{column} can have at most 2 decimal places (tetri precision)");
            return 0;
        }
        return (int)tetri;
    }
}
