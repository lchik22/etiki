namespace Api.Domain;

/// <summary>A driver's vehicle. The plate is internal vetting data, never shown publicly.</summary>
public class Vehicle
{
    public long Id { get; set; }

    public long DriverId { get; set; }

    public Driver Driver { get; set; } = null!;

    public long VehicleClassId { get; set; }

    public VehicleClass VehicleClass { get; set; } = null!;

    public string Make { get; set; } = null!;

    public string Model { get; set; } = null!;

    public int Year { get; set; }

    public string Plate { get; set; } = null!;

    public int Seats { get; set; }

    /// <summary>Object keys in the public media bucket, never full URLs.</summary>
    public string[] Photos { get; set; } = [];

    public DateTime CreatedAtUtc { get; set; } = DateTime.UtcNow;

    public DateTime UpdatedAtUtc { get; set; } = DateTime.UtcNow;
}
