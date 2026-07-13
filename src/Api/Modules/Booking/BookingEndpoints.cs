using Api.Infrastructure;

namespace Api.Modules.Booking;

public static class BookingEndpoints
{
    public static IEndpointRouteBuilder MapBookingEndpoints(this IEndpointRouteBuilder app)
    {
        app.MapPost("/api/v1/bookings/quote", Quote)
            .WithValidation<BookingQuoteRequest>();

        return app;
    }

    private static async Task<IResult> Quote(
        BookingQuoteRequest request,
        IBookingQuoteService quoteService,
        CancellationToken cancellationToken)
    {
        var result = await quoteService.QuoteAsync(
            request.RouteSlug,
            request.VehicleClassCode,
            request.AddOnCodes,
            cancellationToken);

        if (result.Quote is { } quote)
        {
            var snapshot = quote.PriceSnapshot;
            return TypedResults.Ok(new BookingQuoteResponse(
                snapshot.Route.Slug,
                snapshot.Route.TitleEn,
                snapshot.VehicleClass.Code,
                snapshot.VehicleClass.NameEn,
                snapshot.Route.PriceTetri,
                snapshot.AddOns
                    .Select(addOn => new BookingQuoteAddOnResponse(
                        addOn.Code, addOn.NameEn, addOn.PriceTetri))
                    .ToList(),
                snapshot.TotalTetri));
        }

        return result.Error switch
        {
            BookingQuoteError.RouteUnavailable => TypedResults.Problem(
                title: "Route is unavailable.",
                detail: "The selected route does not exist or is not published.",
                statusCode: StatusCodes.Status404NotFound),
            BookingQuoteError.VehicleClassUnavailable => TypedResults.Problem(
                title: "Vehicle class is unavailable.",
                detail: "The selected route has no price for that vehicle class.",
                statusCode: StatusCodes.Status422UnprocessableEntity),
            BookingQuoteError.AddOnsUnavailable => TypedResults.Problem(
                title: "One or more add-ons are unavailable.",
                detail: $"Unavailable add-on codes: {string.Join(", ", result.UnavailableCodes)}.",
                statusCode: StatusCodes.Status422UnprocessableEntity),
            _ => throw new InvalidOperationException("The quote service returned neither a quote nor an error."),
        };
    }
}
