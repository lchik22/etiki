using Api.Infrastructure;
using Microsoft.EntityFrameworkCore;

namespace Api.Modules.Booking;

public enum BookingQuoteError
{
    RouteUnavailable,
    VehicleClassUnavailable,
    PassengerCountUnsupported,
    AddOnsUnavailable,
}

/// <summary>An add-on selected by the quote, ready to become a snapshotted booking row.</summary>
public sealed record QuotedAddOn(long AddOnId, AddOnPriceSnapshot Price);

/// <summary>
/// Server-authoritative priced selection. The submit flow uses the ids for
/// relationships and persists <see cref="PriceSnapshotJson"/> unchanged.
/// </summary>
public sealed record BookingQuote(
    long RouteProductId,
    long VehicleClassId,
    IReadOnlyList<QuotedAddOn> AddOns,
    BookingPriceSnapshot PriceSnapshot)
{
    public int TotalTetri => PriceSnapshot.TotalTetri;

    public string PriceSnapshotJson => PriceSnapshot.ToJson();
}

public sealed record BookingQuoteResult(
    BookingQuote? Quote,
    BookingQuoteError? Error,
    IReadOnlyList<string> UnavailableCodes)
{
    public static BookingQuoteResult Success(BookingQuote quote) => new(quote, null, []);

    public static BookingQuoteResult Failure(
        BookingQuoteError error, IReadOnlyList<string>? unavailableCodes = null) =>
        new(null, error, unavailableCodes ?? []);
}

public interface IBookingQuoteService
{
    Task<BookingQuoteResult> QuoteAsync(
        string routeSlug,
        string vehicleClassCode,
        int pax,
        IReadOnlyCollection<string> addOnCodes,
        CancellationToken cancellationToken = default);
}

public sealed class BookingQuoteService(AppDbContext db) : IBookingQuoteService
{
    public async Task<BookingQuoteResult> QuoteAsync(
        string routeSlug,
        string vehicleClassCode,
        int pax,
        IReadOnlyCollection<string> addOnCodes,
        CancellationToken cancellationToken = default)
    {
        var route = await db.RouteProducts
            .AsNoTracking()
            .Where(candidate => candidate.Slug == routeSlug && candidate.Published)
            .Select(candidate => new { candidate.Id, candidate.Slug, candidate.TitleEn })
            .SingleOrDefaultAsync(cancellationToken);
        if (route is null)
        {
            return BookingQuoteResult.Failure(BookingQuoteError.RouteUnavailable);
        }

        var routePrice = await db.PriceMatrixEntries
            .AsNoTracking()
            .Where(entry =>
                entry.RouteProductId == route.Id && entry.VehicleClass.Code == vehicleClassCode)
            .Select(entry => new
            {
                entry.VehicleClassId,
                entry.VehicleClass.Code,
                entry.VehicleClass.NameEn,
                entry.VehicleClass.MinPax,
                entry.VehicleClass.MaxPax,
                entry.PriceTetri,
            })
            .SingleOrDefaultAsync(cancellationToken);
        if (routePrice is null)
        {
            return BookingQuoteResult.Failure(BookingQuoteError.VehicleClassUnavailable);
        }

        if (pax < routePrice.MinPax || pax > routePrice.MaxPax)
        {
            return BookingQuoteResult.Failure(BookingQuoteError.PassengerCountUnsupported);
        }

        var selectedAddOns = addOnCodes.Count == 0
            ? []
            : await db.AddOns
                .AsNoTracking()
                .Where(addOn => addOnCodes.Contains(addOn.Code) && addOn.Active)
                .OrderBy(addOn => addOn.Code)
                .Select(addOn => new QuotedAddOn(
                    addOn.Id,
                    new AddOnPriceSnapshot(addOn.Code, addOn.NameEn, addOn.PriceTetri)))
                .ToListAsync(cancellationToken);

        var unavailableCodes = addOnCodes
            .Except(selectedAddOns.Select(addOn => addOn.Price.Code), StringComparer.Ordinal)
            .Order(StringComparer.Ordinal)
            .ToArray();
        if (unavailableCodes.Length > 0)
        {
            return BookingQuoteResult.Failure(BookingQuoteError.AddOnsUnavailable, unavailableCodes);
        }

        var snapshot = BookingPriceSnapshot.Calculate(
            new RoutePriceSnapshot(route.Slug, route.TitleEn, routePrice.PriceTetri),
            new VehicleClassPriceSnapshot(routePrice.Code, routePrice.NameEn),
            selectedAddOns.Select(addOn => addOn.Price));
        var quote = new BookingQuote(
            route.Id,
            routePrice.VehicleClassId,
            selectedAddOns,
            snapshot);
        return BookingQuoteResult.Success(quote);
    }
}
