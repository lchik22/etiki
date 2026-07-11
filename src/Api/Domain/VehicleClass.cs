namespace Api.Domain;

/// <summary>
/// Vehicle category priced in the route price matrix. Reference data seeded in
/// migrations; not editable at runtime.
/// </summary>
public class VehicleClass
{
    public long Id { get; set; }

    /// <summary>Stable machine code (e.g. "sedan"), referenced by the CSV importer.</summary>
    public string Code { get; set; } = null!;

    public string NameEn { get; set; } = null!;

    public int MinPax { get; set; }

    public int MaxPax { get; set; }
}
