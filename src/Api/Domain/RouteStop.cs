namespace Api.Domain;

/// <summary>One ordered stop on a route; the sequence is unique per route.</summary>
public class RouteStop
{
    public long Id { get; set; }

    public long RouteProductId { get; set; }

    public RouteProduct RouteProduct { get; set; } = null!;

    /// <summary>1-based position within the route.</summary>
    public int Order { get; set; }

    public long PlaceId { get; set; }

    public Place Place { get; set; } = null!;

    /// <summary>Planned time at the stop; 0 for drive-past or photo stops.</summary>
    public int StayMinutes { get; set; }

    public string? NoteEn { get; set; }
}
