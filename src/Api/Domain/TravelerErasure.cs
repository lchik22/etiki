namespace Api.Domain;

/// <summary>
/// PII-free evidence of one completed traveler erasure. The source address is
/// deliberately absent so this audit record cannot recreate the erased identity.
/// </summary>
public class TravelerErasure
{
    public const string NonNegativeCountsConstraintName = "CK_TravelerErasures_NonNegativeCounts";

    public long Id { get; set; }

    public long ExecutedByUserId { get; set; }

    public AppUser ExecutedByUser { get; set; } = null!;

    public int AccountCount { get; set; }

    public int BookingCount { get; set; }

    public int ReviewCount { get; set; }

    public int CustomTripRequestCount { get; set; }

    public int ConsentRecordCount { get; set; }

    public int EmailLogCount { get; set; }

    public DateTime AtUtc { get; set; }
}
