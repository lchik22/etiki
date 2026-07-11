namespace Api.Domain;

/// <summary>
/// Precomputed driving distance between two places, directional. One row per
/// ordered pair; itinerary math never calls a routing API at request time.
/// </summary>
public class PlaceDriveTime
{
    public long Id { get; set; }

    public long FromPlaceId { get; set; }

    public Place FromPlace { get; set; } = null!;

    public long ToPlaceId { get; set; }

    public Place ToPlace { get; set; } = null!;

    public int Minutes { get; set; }

    public int Km { get; set; }
}
