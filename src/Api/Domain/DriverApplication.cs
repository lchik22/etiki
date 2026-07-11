namespace Api.Domain;

public enum DriverApplicationStatus
{
    New = 1,
    InProgress = 2,

    /// <summary>A driver record was created from this application.</summary>
    Converted = 3,

    Closed = 4,
}

/// <summary>
/// Raw submission from the public "drive with us" form, handled manually by
/// admin. Free-text fields are kept as submitted; structure lives on the
/// <see cref="Driver"/> record created at conversion.
/// </summary>
public class DriverApplication
{
    public long Id { get; set; }

    public string Name { get; set; } = null!;

    public string Phone { get; set; } = null!;

    public string Email { get; set; } = null!;

    public string City { get; set; } = null!;

    public string VehicleDesc { get; set; } = null!;

    public string Languages { get; set; } = null!;

    public DriverApplicationStatus Status { get; set; } = DriverApplicationStatus.New;

    public DateTime CreatedAtUtc { get; set; } = DateTime.UtcNow;

    public DateTime UpdatedAtUtc { get; set; } = DateTime.UtcNow;
}
