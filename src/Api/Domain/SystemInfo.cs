namespace Api.Domain;

/// <summary>
/// Key–value record used to verify that the migration pipeline and database
/// connectivity work end to end (e.g. stores the applied schema marker).
/// </summary>
public class SystemInfo
{
    public long Id { get; set; }

    public required string Key { get; set; }

    public required string Value { get; set; }

    public DateTime UpdatedAtUtc { get; set; }
}
