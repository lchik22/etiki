namespace Api.Domain;

/// <summary>
/// A visitable location (sight, town, viewpoint) referenced by route stops and
/// drive times. Catalog data enters via the CSV importer or the admin console.
/// </summary>
public class Place
{
    public long Id { get; set; }

    /// <summary>URL-safe identifier; the importer upserts by this value.</summary>
    public string Slug { get; set; } = null!;

    public string NameEn { get; set; } = null!;

    public string Region { get; set; } = null!;

    public double? Lat { get; set; }

    public double? Lng { get; set; }

    public string[] Tags { get; set; } = [];

    /// <summary>First month (1–12) the place is open/reachable; null = all year.</summary>
    public int? OpenMonthFrom { get; set; }

    /// <summary>Last month (1–12) the place is open/reachable; null = all year.</summary>
    public int? OpenMonthTo { get; set; }

    public string? HoursNote { get; set; }

    /// <summary>Reaching the place requires a 4x4 vehicle (limits eligible vehicle classes).</summary>
    public bool FourWdRequired { get; set; }

    public string? DescriptionEn { get; set; }

    /// <summary>Object keys in the public media bucket, never full URLs.</summary>
    public string[] Photos { get; set; } = [];

    public DateTime CreatedAtUtc { get; set; } = DateTime.UtcNow;

    public DateTime UpdatedAtUtc { get; set; } = DateTime.UtcNow;
}
