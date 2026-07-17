namespace Api.Domain;

public enum CustomTripRequestStatus
{
    New = 1,
    InProgress = 2,

    /// <summary>A booking was created from this request.</summary>
    Converted = 3,

    Closed = 4,
}

/// <summary>
/// Raw submission from the public custom trip form, for trips the route catalog
/// does not cover. Handled manually by admin; conversion is a manually created
/// booking. Free-text fields are kept as submitted.
/// </summary>
public class CustomTripRequest
{
    public long Id { get; set; }

    public string Name { get; set; } = null!;

    public string Email { get; set; } = null!;

    public string Phone { get; set; } = null!;

    /// <summary>The trip the traveler is asking for, in their own words.</summary>
    public string Description { get; set; } = null!;

    /// <summary>First travel date, when the traveler already has one in mind.</summary>
    public DateOnly? DateFrom { get; set; }

    /// <summary>Last travel date; equal to <see cref="DateFrom"/> for a single-day idea.</summary>
    public DateOnly? DateTo { get; set; }

    public int? Pax { get; set; }

    /// <summary>Budget the traveler has in mind, in tetri. Trips are priced and charged in GEL.</summary>
    public int? BudgetTetri { get; set; }

    public CustomTripRequestStatus Status { get; set; } = CustomTripRequestStatus.New;

    public DateTime CreatedAtUtc { get; set; } = DateTime.UtcNow;

    public DateTime UpdatedAtUtc { get; set; } = DateTime.UtcNow;
}
