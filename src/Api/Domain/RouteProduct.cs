namespace Api.Domain;

public enum RouteType
{
    /// <summary>One-way transfer (e.g. airport ↔ city).</summary>
    Transfer = 1,

    /// <summary>Round trip returning to the departure place the same day.</summary>
    DayTrip = 2,
}

/// <summary>
/// A bookable route product: a fixed itinerary with per-vehicle-class prices.
/// Only published routes are visible on the public API.
/// </summary>
public class RouteProduct
{
    public long Id { get; set; }

    /// <summary>URL-safe identifier; the importer upserts by this value.</summary>
    public string Slug { get; set; } = null!;

    public string TitleEn { get; set; } = null!;

    public string SummaryEn { get; set; } = null!;

    public RouteType Type { get; set; }

    public decimal DurationHours { get; set; }

    /// <summary>First month (1–12) the route operates; null = all year.</summary>
    public int? ActiveMonthFrom { get; set; }

    /// <summary>Last month (1–12) the route operates; null = all year.</summary>
    public int? ActiveMonthTo { get; set; }

    public long DeparturePlaceId { get; set; }

    public Place DeparturePlace { get; set; } = null!;

    public bool Published { get; set; }

    public List<RouteStop> Stops { get; set; } = [];

    public List<PriceMatrixEntry> Prices { get; set; } = [];

    public DateTime CreatedAtUtc { get; set; } = DateTime.UtcNow;

    public DateTime UpdatedAtUtc { get; set; } = DateTime.UtcNow;
}
