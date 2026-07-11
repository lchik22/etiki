namespace Api.Domain;

/// <summary>Optional booking extra (e.g. child seat) with a fixed price.</summary>
public class AddOn
{
    public long Id { get; set; }

    /// <summary>Stable machine code; the importer upserts by this value.</summary>
    public string Code { get; set; } = null!;

    public string NameEn { get; set; } = null!;

    /// <summary>Price in tetri (integer GEL cents).</summary>
    public int PriceTetri { get; set; }

    public bool Active { get; set; }

    public DateTime CreatedAtUtc { get; set; } = DateTime.UtcNow;

    public DateTime UpdatedAtUtc { get; set; } = DateTime.UtcNow;
}
