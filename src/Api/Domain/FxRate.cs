namespace Api.Domain;

/// <summary>An official display rate expressed as GEL per one foreign-currency unit.</summary>
public class FxRate
{
    public long Id { get; set; }

    public DateOnly RateDate { get; set; }

    public string CurrencyCode { get; set; } = null!;

    public decimal GelPerUnit { get; set; }

    public DateTime ImportedAtUtc { get; set; } = DateTime.UtcNow;
}
