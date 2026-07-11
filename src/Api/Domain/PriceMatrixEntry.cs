namespace Api.Domain;

/// <summary>
/// Fixed price for one route in one vehicle class; one row per (route, class)
/// pair. Bookings snapshot this value at submit — later edits never reprice
/// existing bookings.
/// </summary>
public class PriceMatrixEntry
{
    public long Id { get; set; }

    public long RouteProductId { get; set; }

    public RouteProduct RouteProduct { get; set; } = null!;

    public long VehicleClassId { get; set; }

    public VehicleClass VehicleClass { get; set; } = null!;

    /// <summary>Price in tetri (integer GEL cents).</summary>
    public int PriceTetri { get; set; }
}
