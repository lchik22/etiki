using Api.Infrastructure;

namespace Api.Modules.Booking;

public static class BookingEndpoints
{
    public static IEndpointRouteBuilder MapBookingEndpoints(this IEndpointRouteBuilder app)
    {
        app.MapPost("/api/v1/bookings/quote", Quote)
            .WithValidation<BookingQuoteRequest>();
        app.MapPost("/api/v1/bookings", Submit)
            .WithValidation<BookingSubmitRequest>();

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
            request.Pax,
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

        return QuoteFailure(result);
    }

    private static async Task<IResult> Submit(
        BookingSubmitRequest request,
        HttpContext httpContext,
        IBookingSubmissionService submissionService,
        CancellationToken cancellationToken)
    {
        var result = await submissionService.SubmitAsync(
            request,
            httpContext.Connection.RemoteIpAddress?.ToString(),
            cancellationToken);

        if (result.Outcome == BookingSubmissionOutcome.Submitted && result.Booking is { } booking)
        {
            return Results.Json(
                new BookingSubmitResponse(
                    booking.PublicCode,
                    "pending_confirmation",
                    booking.TotalTetri,
                    result.OfferCount),
                statusCode: StatusCodes.Status201Created);
        }

        return result.Outcome switch
        {
            BookingSubmissionOutcome.QuoteUnavailable => QuoteFailure(result.QuoteResult!),
            BookingSubmissionOutcome.NoEligibleDrivers => TypedResults.Problem(
                title: "No driver is currently available.",
                detail: "Choose another date, vehicle class, or driver and try again.",
                statusCode: StatusCodes.Status409Conflict),
            BookingSubmissionOutcome.VerificationRejected => TypedResults.Problem(
                title: "Verification failed.",
                detail: "Complete the verification challenge again and resubmit.",
                statusCode: StatusCodes.Status400BadRequest),
            BookingSubmissionOutcome.VerificationUnavailable => TypedResults.Problem(
                title: "Verification is temporarily unavailable.",
                detail: "No booking was created. Please try again shortly.",
                statusCode: StatusCodes.Status503ServiceUnavailable),
            _ => throw new InvalidOperationException("The submission service returned an incomplete result."),
        };
    }

    private static IResult QuoteFailure(BookingQuoteResult result) => result.Error switch
    {
        BookingQuoteError.RouteUnavailable => TypedResults.Problem(
            title: "Route is unavailable.",
            detail: "The selected route does not exist or is not published.",
            statusCode: StatusCodes.Status404NotFound),
        BookingQuoteError.VehicleClassUnavailable => TypedResults.Problem(
            title: "Vehicle class is unavailable.",
            detail: "The selected route has no price for that vehicle class.",
            statusCode: StatusCodes.Status422UnprocessableEntity),
        BookingQuoteError.PassengerCountUnsupported => TypedResults.Problem(
            title: "Passenger count is not supported.",
            detail: "Choose a vehicle class that supports the requested passenger count.",
            statusCode: StatusCodes.Status422UnprocessableEntity),
        BookingQuoteError.AddOnsUnavailable => TypedResults.Problem(
            title: "One or more add-ons are unavailable.",
            detail: $"Unavailable add-on codes: {string.Join(", ", result.UnavailableCodes)}.",
            statusCode: StatusCodes.Status422UnprocessableEntity),
        _ => throw new InvalidOperationException("The quote service returned neither a quote nor an error."),
    };
}
