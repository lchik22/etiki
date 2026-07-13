using System.Text.Json;

namespace Api.Modules.Booking;

/// <summary>The route portion of the price agreed at booking time.</summary>
public sealed record RoutePriceSnapshot(string Slug, string TitleEn, int PriceTetri);

/// <summary>The vehicle class label agreed at booking time.</summary>
public sealed record VehicleClassPriceSnapshot(string Code, string NameEn);

/// <summary>One selected extra and its agreed price.</summary>
public sealed record AddOnPriceSnapshot(string Code, string NameEn, int PriceTetri);

/// <summary>
/// Immutable price breakdown persisted with a booking. Catalog names and prices
/// can change later without altering what the traveler agreed to.
/// </summary>
public sealed record BookingPriceSnapshot(
    int SchemaVersion,
    RoutePriceSnapshot Route,
    VehicleClassPriceSnapshot VehicleClass,
    IReadOnlyList<AddOnPriceSnapshot> AddOns,
    int TotalTetri)
{
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);

    public static BookingPriceSnapshot Calculate(
        RoutePriceSnapshot route,
        VehicleClassPriceSnapshot vehicleClass,
        IEnumerable<AddOnPriceSnapshot> addOns)
    {
        ArgumentNullException.ThrowIfNull(route);
        ArgumentNullException.ThrowIfNull(vehicleClass);
        ArgumentNullException.ThrowIfNull(addOns);

        if (route.PriceTetri < 0)
        {
            throw new ArgumentOutOfRangeException(nameof(route), "Route price cannot be negative.");
        }

        var orderedAddOns = addOns.OrderBy(addOn => addOn.Code, StringComparer.Ordinal).ToArray();
        var totalTetri = route.PriceTetri;
        foreach (var addOn in orderedAddOns)
        {
            if (addOn.PriceTetri < 0)
            {
                throw new ArgumentOutOfRangeException(nameof(addOns), "Add-on price cannot be negative.");
            }

            totalTetri = checked(totalTetri + addOn.PriceTetri);
        }

        return new BookingPriceSnapshot(1, route, vehicleClass, orderedAddOns, totalTetri);
    }

    public string ToJson() => JsonSerializer.Serialize(this, JsonOptions);
}
