using Api.Domain;
using Api.Infrastructure;
using Api.Infrastructure.RateLimiting;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace Api.Modules.Booking;

public static class BookingEndpoints
{
    public static IEndpointRouteBuilder MapBookingEndpoints(this IEndpointRouteBuilder app)
    {
        app.MapGet("/api/v1/bookings/options", GetOptions);
        app.MapPost("/api/v1/bookings/quote", Quote)
            .WithValidation<BookingQuoteRequest>();
        app.MapPost("/api/v1/bookings", Submit)
            .WithValidation<BookingSubmitRequest>()
            .RequireRateLimiting(RateLimitPolicies.BookingSubmit);
        app.MapPost("/api/v1/bookings/manage/view", View)
            .WithValidation<BookingManageTokenRequest>();
        app.MapPost("/api/v1/bookings/manage/cancel", Cancel)
            .WithValidation<BookingManageTokenRequest>();

        return app;
    }

    /// <summary>
    /// Publishes the selectable travel-date range, derived from the same lead
    /// time and horizon the submit path enforces, and the cancellation tiers the
    /// refund calculator applies.
    /// </summary>
    private static IResult GetOptions(
        IOptions<BookingOptions> options,
        BookingPickupWindow pickupWindow)
    {
        var settings = options.Value;
        var (earliest, latest) = pickupWindow.SelectableDates();

        return TypedResults.Ok(new BookingOptionsResponse(
            settings.MinLeadTimeHours,
            settings.MaxBookingHorizonDays,
            earliest,
            latest,
            new BookingCancellationPolicyResponse(
                settings.CancellationFullRefundHours,
                settings.CancellationPartialRefundHours,
                settings.CancellationPartialRefundPct)));
    }

    private static async Task<IResult> View(
        BookingManageTokenRequest request,
        HttpResponse response,
        AppDbContext db,
        IBookingManageLinkService links,
        BookingRefundCalculator refundCalculator,
        TimeProvider timeProvider,
        CancellationToken cancellationToken)
    {
        response.Headers.CacheControl = "no-store";
        if (!links.TryReadToken(
                request.Token,
                BookingManageTokenPurpose.View,
                out var bookingId))
        {
            return InvalidManageLink();
        }

        var booking = await db.Bookings
            .AsNoTracking()
            .AsSplitQuery()
            .Include(row => row.RouteProduct)
            .Include(row => row.VehicleClass)
            .Include(row => row.AddOns).ThenInclude(item => item.AddOn)
            .Include(row => row.Driver).ThenInclude(driver => driver!.User)
            .Include(row => row.Driver).ThenInclude(driver => driver!.Vehicles)
            .SingleOrDefaultAsync(row => row.Id == bookingId, cancellationToken);
        if (booking is null || booking.PersonalDataErasedAtUtc is not null)
        {
            return InvalidManageLink();
        }

        var canCancel = BookingTransitionMatrix.IsLegal(
            booking.Status,
            BookingStatus.CancelledByTraveler);
        var cancelToken = canCancel
            ? links.IssueToken(booking.Id, BookingManageTokenPurpose.Cancel)
            : null;
        int? cancellationRefundTetri = canCancel
            ? refundCalculator.Calculate(
                booking.TotalTetri,
                booking.Status,
                booking.PickupAtUtc,
                timeProvider.GetUtcNow().UtcDateTime,
                BookingCancellationCause.Traveler)
            : null;
        var driver = MapDriver(booking);

        return TypedResults.Ok(new BookingManageViewResponse(
            booking.PublicCode,
            BookingStatusValue(booking.Status),
            booking.RouteProduct.TitleEn,
            booking.TravelDate,
            booking.PickupTime,
            booking.PickupText,
            booking.DropoffText,
            booking.VehicleClass.NameEn,
            booking.Pax,
            booking.AddOns
                .OrderBy(item => item.Id)
                .Select(item => new BookingManageAddOnResponse(
                    item.AddOn.NameEn,
                    item.PriceTetri))
                .ToList(),
            booking.TotalTetri,
            driver,
            canCancel,
            cancellationRefundTetri,
            cancelToken));
    }

    private static async Task<IResult> Cancel(
        BookingManageTokenRequest request,
        HttpResponse response,
        AppDbContext db,
        IBookingManageLinkService links,
        IBookingStateMachine stateMachine,
        CancellationToken cancellationToken)
    {
        response.Headers.CacheControl = "no-store";
        if (!links.TryReadToken(
                request.Token,
                BookingManageTokenPurpose.Cancel,
                out var bookingId))
        {
            return InvalidManageLink();
        }

        var booking = await db.Bookings
            .AsNoTracking()
            .Where(row => row.Id == bookingId)
            .Select(row => new { row.PublicCode, row.PersonalDataErasedAtUtc })
            .SingleOrDefaultAsync(cancellationToken);
        if (booking is null || booking.PersonalDataErasedAtUtc is not null)
        {
            return InvalidManageLink();
        }

        var result = await stateMachine.CancelByTravelerAsync(
            bookingId,
            BookingActor.Traveler,
            ct: cancellationToken);
        return result.Outcome switch
        {
            BookingCancelOutcome.Cancelled or BookingCancelOutcome.AlreadyCancelled =>
                TypedResults.Ok(new BookingManageCancelResponse(
                    booking.PublicCode,
                    BookingStatusValue(BookingStatus.CancelledByTraveler),
                    result.RefundTetri ?? throw new InvalidOperationException(
                        "A successful cancellation result must include a refund amount."))),
            BookingCancelOutcome.NotAllowed => TypedResults.Problem(
                title: "This booking cannot be cancelled.",
                detail: "Its current status no longer permits traveler cancellation.",
                statusCode: StatusCodes.Status409Conflict),
            _ => throw new InvalidOperationException(
                $"Unknown cancellation outcome '{result.Outcome}'."),
        };
    }

    private static BookingManageDriverResponse? MapDriver(Api.Domain.Booking booking)
    {
        if (booking.Driver is not { } driver)
        {
            return null;
        }

        var vehicle = driver.Vehicles
            .Where(item => item.VehicleClassId == booking.VehicleClassId)
            .OrderBy(item => item.Id)
            .FirstOrDefault();
        return new BookingManageDriverResponse(
            driver.DisplayName,
            driver.Photo,
            driver.User?.PhoneNumber,
            vehicle?.Make,
            vehicle?.Model,
            vehicle?.Year,
            vehicle?.Plate);
    }

    private static string BookingStatusValue(BookingStatus status) => status switch
    {
        BookingStatus.PendingPayment => "pending_payment",
        BookingStatus.PendingConfirmation => "pending_confirmation",
        BookingStatus.Confirmed => "confirmed",
        BookingStatus.Declined => "declined",
        BookingStatus.Expired => "expired",
        BookingStatus.Abandoned => "abandoned",
        BookingStatus.CancelledByTraveler => "cancelled_by_traveler",
        BookingStatus.CancelledByDriver => "cancelled_by_driver",
        BookingStatus.Completed => "completed",
        _ => throw new ArgumentOutOfRangeException(nameof(status), status, null),
    };

    private static IResult InvalidManageLink() => TypedResults.Problem(
        title: "Booking link is invalid.",
        statusCode: StatusCodes.Status404NotFound);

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
            var checkoutUrl = result.CheckoutUrl
                ?? throw new InvalidOperationException(
                    "An online booking was created without a checkout URL.");
            return Results.Json(
                new BookingSubmitResponse(
                    booking.PublicCode,
                    "pending_payment",
                    booking.TotalTetri,
                    checkoutUrl.OriginalString),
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
