using Api.Domain;
using Api.Infrastructure;
using Api.Infrastructure.Auditing;
using Api.Modules.Identity;
using Microsoft.EntityFrameworkCore;

namespace Api.Modules.Booking;

public sealed record AdminBookingSummaryResponse(
    long Id,
    string PublicCode,
    string Status,
    string Source,
    string RouteTitle,
    DateOnly TravelDate,
    TimeOnly PickupTime,
    string ContactName,
    string? DriverName,
    int TotalTetri);

public sealed record AdminBookingListResponse(
    int Total,
    int Page,
    int PageSize,
    IReadOnlyList<AdminBookingSummaryResponse> Items);

public sealed record AdminBookingAddOnResponse(
    long Id,
    string Code,
    string Name,
    int PriceTetri);

public sealed record AdminBookingDriverResponse(
    long Id,
    string DisplayName,
    string? Phone,
    string? Photo);

public sealed record AdminBookingTransitionResponse(
    long Id,
    string? FromStatus,
    string ToStatus,
    string ActorType,
    long? ActorId,
    string? ActorName,
    string? Note,
    int? RefundTetri,
    DateTime AtUtc);

public sealed record AdminBookingOfferResponse(
    long Id,
    long DriverId,
    string DriverName,
    string Status,
    DateTime SentAtUtc,
    DateTime? RemindedAtUtc,
    DateTime? RespondedAtUtc,
    long? TelegramMessageId,
    string? DeclineReason,
    string? Note);

public sealed record AdminBookingDriverOptionResponse(long Id, string DisplayName);

public sealed record AdminBookingDetailResponse(
    long Id,
    string PublicCode,
    string Status,
    string Source,
    string PaymentMethod,
    string CollectedBy,
    string DispatchMode,
    long RouteId,
    string RouteTitle,
    DateOnly TravelDate,
    TimeOnly PickupTime,
    DateTime PickupAtUtc,
    string PickupText,
    string? DropoffText,
    long VehicleClassId,
    string VehicleClassCode,
    string VehicleClassName,
    int Pax,
    string? FlightNumber,
    string? Notes,
    string? AdminNotes,
    string ContactName,
    string ContactEmail,
    string ContactPhone,
    string Locale,
    int TotalTetri,
    decimal? CommissionPct,
    DateTime StatusChangedAtUtc,
    AdminBookingDriverResponse? Driver,
    IReadOnlyList<AdminBookingAddOnResponse> AddOns,
    IReadOnlyList<AdminBookingTransitionResponse> Transitions,
    IReadOnlyList<AdminBookingOfferResponse> Offers,
    IReadOnlyList<AdminBookingDriverOptionResponse> ReassignmentDrivers,
    bool CanCancelAsTraveler,
    bool CanCancelAsDriver,
    int? RefundQuoteTetri);

public sealed record AdminCancelBookingResponse(
    int RefundTetri,
    AdminBookingDetailResponse Booking);

public static class AdminBookingEndpoints
{
    private const int MaxPageSize = 100;

    public static IEndpointRouteBuilder MapAdminBookingEndpoints(this IEndpointRouteBuilder app)
    {
        var group = app.MapGroup("/api/v1/admin/bookings")
            .RequireAuthorization(AuthPolicies.Admin);

        group.MapGet("/", ListBookings);
        group.MapGet("/{id:long}", GetBooking);
        group.MapPost("/", CreateManualBooking)
            .WithValidation<AdminManualBookingRequest>();
        group.MapPost("/{id:long}/reassign", Reassign)
            .WithValidation<AdminReassignBookingRequest>();
        group.MapPost("/{id:long}/cancel", Cancel)
            .WithValidation<AdminCancelBookingRequest>();

        return app;
    }

    private static async Task<IResult> ListBookings(
        HttpResponse response,
        AppDbContext db,
        CancellationToken cancellationToken,
        string? status = null,
        DateOnly? dateFrom = null,
        DateOnly? dateTo = null,
        int page = 1,
        int pageSize = 20)
    {
        NoStore(response);
        if (page < 1 || pageSize is < 1 or > MaxPageSize)
        {
            return TypedResults.Problem(
                title: "Invalid page.",
                detail: $"Page must be positive and page size must be between 1 and {MaxPageSize}.",
                statusCode: StatusCodes.Status400BadRequest);
        }

        if (dateFrom > dateTo)
        {
            return TypedResults.Problem(
                title: "Invalid date range.",
                detail: "The start date must not be later than the end date.",
                statusCode: StatusCodes.Status400BadRequest);
        }

        BookingStatus? statusFilter = null;
        if (!string.IsNullOrWhiteSpace(status))
        {
            if (!TryParseStatus(status, out var parsed))
            {
                return TypedResults.Problem(
                    title: "Unknown booking status.",
                    detail: "Use a booking status value returned by this API.",
                    statusCode: StatusCodes.Status400BadRequest);
            }

            statusFilter = parsed;
        }

        var query = db.Bookings.AsNoTracking();
        if (statusFilter is { } requiredStatus)
        {
            query = query.Where(booking => booking.Status == requiredStatus);
        }

        if (dateFrom is { } from)
        {
            query = query.Where(booking => booking.TravelDate >= from);
        }

        if (dateTo is { } to)
        {
            query = query.Where(booking => booking.TravelDate <= to);
        }

        var total = await query.CountAsync(cancellationToken);
        var rows = await query
            .OrderByDescending(booking => booking.TravelDate)
            .ThenByDescending(booking => booking.PickupTime)
            .ThenByDescending(booking => booking.Id)
            .Skip((page - 1) * pageSize)
            .Take(pageSize)
            .Select(booking => new
            {
                booking.Id,
                booking.PublicCode,
                booking.Status,
                booking.Source,
                RouteTitle = booking.RouteProduct.TitleEn,
                booking.TravelDate,
                booking.PickupTime,
                booking.ContactName,
                DriverName = booking.Driver == null ? null : booking.Driver.DisplayName,
                booking.TotalTetri,
            })
            .ToListAsync(cancellationToken);

        return TypedResults.Ok(new AdminBookingListResponse(
            total,
            page,
            pageSize,
            rows.Select(row => new AdminBookingSummaryResponse(
                row.Id,
                row.PublicCode,
                StatusValue(row.Status),
                SourceValue(row.Source),
                row.RouteTitle,
                row.TravelDate,
                row.PickupTime,
                row.ContactName,
                row.DriverName,
                row.TotalTetri))
                .ToList()));
    }

    private static async Task<IResult> GetBooking(
        long id,
        HttpResponse response,
        AppDbContext db,
        BookingRefundCalculator refundCalculator,
        TimeProvider timeProvider,
        CancellationToken cancellationToken)
    {
        NoStore(response);
        var detail = await LoadDetailAsync(
            db, refundCalculator, timeProvider, id, cancellationToken);
        return detail is null ? TypedResults.NotFound() : TypedResults.Ok(detail);
    }

    private static async Task<IResult> CreateManualBooking(
        AdminManualBookingRequest request,
        HttpResponse response,
        ICurrentActor currentActor,
        IBookingSubmissionService submissionService,
        AppDbContext db,
        BookingRefundCalculator refundCalculator,
        TimeProvider timeProvider,
        CancellationToken cancellationToken)
    {
        NoStore(response);
        var actor = AdminActor(currentActor);
        var result = await submissionService.SubmitManualAsync(request, actor, cancellationToken);
        if (result.Outcome == BookingSubmissionOutcome.Submitted && result.Booking is { } booking)
        {
            var detail = await LoadDetailAsync(
                db, refundCalculator, timeProvider, booking.Id, cancellationToken)
                ?? throw new InvalidOperationException($"New booking {booking.Id} could not be loaded.");
            return TypedResults.Created($"/api/v1/admin/bookings/{booking.Id}", detail);
        }

        return SubmissionFailure(result);
    }

    private static async Task<IResult> Reassign(
        long id,
        AdminReassignBookingRequest request,
        HttpResponse response,
        ICurrentActor currentActor,
        IBookingStateMachine stateMachine,
        AppDbContext db,
        BookingRefundCalculator refundCalculator,
        TimeProvider timeProvider,
        CancellationToken cancellationToken)
    {
        NoStore(response);
        var outcome = await stateMachine.ReassignAsync(
            id, request.DriverId, AdminActor(currentActor), cancellationToken);
        if (outcome == ReassignOutcome.Reassigned)
        {
            var detail = await LoadDetailAsync(
                db, refundCalculator, timeProvider, id, cancellationToken)
                ?? throw new InvalidOperationException($"Reassigned booking {id} could not be loaded.");
            return TypedResults.Ok(detail);
        }

        return outcome switch
        {
            ReassignOutcome.NotFound => TypedResults.NotFound(),
            ReassignOutcome.NotConfirmed => Conflict(
                "Booking cannot be reassigned.", "Only a confirmed booking can be reassigned."),
            ReassignOutcome.SameDriver => Conflict(
                "Booking is already assigned.", "Choose a different driver."),
            ReassignOutcome.DriverNotEligible => Conflict(
                "Driver is not eligible.", "Choose an active driver with the required vehicle class."),
            ReassignOutcome.DateConflict => Conflict(
                "Driver already has a trip.", "Choose a driver without a confirmed trip on this date."),
            ReassignOutcome.DateUnavailable => Conflict(
                "Driver is unavailable.", "Choose a driver who has not blocked this date."),
            _ => throw new InvalidOperationException($"Unknown reassignment outcome '{outcome}'."),
        };
    }

    private static async Task<IResult> Cancel(
        long id,
        AdminCancelBookingRequest request,
        HttpResponse response,
        ICurrentActor currentActor,
        IBookingStateMachine stateMachine,
        AppDbContext db,
        BookingRefundCalculator refundCalculator,
        TimeProvider timeProvider,
        CancellationToken cancellationToken)
    {
        NoStore(response);
        var bookingTotal = await db.Bookings
            .AsNoTracking()
            .Where(booking => booking.Id == id)
            .Select(booking => (int?)booking.TotalTetri)
            .SingleOrDefaultAsync(cancellationToken);
        if (bookingTotal is null)
        {
            return TypedResults.NotFound();
        }

        if (request.RefundOverrideTetri > bookingTotal)
        {
            return TypedResults.Problem(
                title: "Refund override is too large.",
                detail: "The refund cannot exceed the booking total.",
                statusCode: StatusCodes.Status422UnprocessableEntity);
        }

        var actor = AdminActor(currentActor);
        int refundTetri;
        if (request.Cause == "driver")
        {
            var outcome = await stateMachine.CancelByDriverAsync(
                id, actor, request.Reason, cancellationToken);
            if (outcome == BookingCancelOutcome.NotAllowed)
            {
                return Conflict(
                    "Booking cannot be cancelled by the driver.",
                    "Only a confirmed booking permits a driver-caused cancellation.");
            }

            refundTetri = bookingTotal.Value;
        }
        else
        {
            var outcome = await stateMachine.CancelByTravelerAsync(
                id,
                actor,
                request.Reason,
                request.RefundOverrideTetri,
                cancellationToken);
            if (outcome.Outcome == BookingCancelOutcome.NotAllowed)
            {
                return Conflict(
                    "Booking cannot be cancelled for the traveler.",
                    "Its current status does not permit traveler cancellation.");
            }

            refundTetri = outcome.RefundTetri
                ?? throw new InvalidOperationException("A successful cancellation must include a refund amount.");
        }

        var detail = await LoadDetailAsync(
            db, refundCalculator, timeProvider, id, cancellationToken)
            ?? throw new InvalidOperationException($"Cancelled booking {id} could not be loaded.");
        return TypedResults.Ok(new AdminCancelBookingResponse(refundTetri, detail));
    }

    private static async Task<AdminBookingDetailResponse?> LoadDetailAsync(
        AppDbContext db,
        BookingRefundCalculator refundCalculator,
        TimeProvider timeProvider,
        long bookingId,
        CancellationToken cancellationToken)
    {
        var booking = await db.Bookings
            .AsNoTracking()
            .AsSplitQuery()
            .Include(row => row.RouteProduct)
            .Include(row => row.VehicleClass)
            .Include(row => row.Driver).ThenInclude(driver => driver!.User)
            .Include(row => row.AddOns).ThenInclude(item => item.AddOn)
            .SingleOrDefaultAsync(row => row.Id == bookingId, cancellationToken);
        if (booking is null)
        {
            return null;
        }

        var transitions = await db.BookingStateTransitions
            .AsNoTracking()
            .Where(transition => transition.BookingId == bookingId)
            .OrderBy(transition => transition.Id)
            .ToListAsync(cancellationToken);
        var adminIds = transitions
            .Where(transition => transition.ActorType == BookingActorType.Admin && transition.ActorId != null)
            .Select(transition => transition.ActorId!.Value)
            .Distinct()
            .ToArray();
        var adminNames = await db.Users
            .AsNoTracking()
            .Where(user => adminIds.Contains(user.Id))
            .ToDictionaryAsync(user => user.Id, user => user.Email ?? user.UserName, cancellationToken);

        var driverIds = transitions
            .Where(transition => transition.ActorType == BookingActorType.Driver && transition.ActorId != null)
            .Select(transition => transition.ActorId!.Value)
            .Distinct()
            .ToArray();
        var driverNames = await db.Drivers
            .AsNoTracking()
            .Where(driver => driverIds.Contains(driver.Id))
            .ToDictionaryAsync(driver => driver.Id, driver => driver.DisplayName, cancellationToken);

        var offers = await db.BookingDispatchOffers
            .AsNoTracking()
            .Where(offer => offer.BookingId == bookingId)
            .OrderBy(offer => offer.Id)
            .Select(offer => new AdminBookingOfferResponse(
                offer.Id,
                offer.DriverId,
                offer.Driver.DisplayName,
                OfferStatusValue(offer.Status),
                offer.SentAtUtc,
                offer.RemindedAtUtc,
                offer.RespondedAtUtc,
                offer.TelegramMessageId,
                offer.DeclineReason,
                offer.Note))
            .ToListAsync(cancellationToken);

        var reassignmentDrivers = booking.Status == BookingStatus.Confirmed
            ? await db.Drivers
                .AsNoTracking()
                .Where(driver => driver.Id != booking.DriverId
                    && driver.Status == DriverStatus.Active
                    && driver.Vehicles.Any(vehicle => vehicle.VehicleClassId == booking.VehicleClassId)
                    && !db.DriverAvailabilityBlocks.Any(block =>
                        block.DriverId == driver.Id && block.Date == booking.TravelDate)
                    && !db.Bookings.Any(other =>
                        other.Id != booking.Id
                        && other.DriverId == driver.Id
                        && other.TravelDate == booking.TravelDate
                        && other.Status == BookingStatus.Confirmed))
                .OrderBy(driver => driver.DisplayName)
                .Select(driver => new AdminBookingDriverOptionResponse(driver.Id, driver.DisplayName))
                .ToListAsync(cancellationToken)
            : [];

        var canCancelAsTraveler = BookingTransitionMatrix.IsLegal(
            booking.Status, BookingStatus.CancelledByTraveler);
        var canCancelAsDriver = BookingTransitionMatrix.IsLegal(
            booking.Status, BookingStatus.CancelledByDriver);
        int? refundQuoteTetri = canCancelAsTraveler
            ? refundCalculator.Calculate(
                booking.TotalTetri,
                booking.Status,
                booking.PickupAtUtc,
                timeProvider.GetUtcNow().UtcDateTime,
                BookingCancellationCause.Traveler)
            : null;

        return new AdminBookingDetailResponse(
            booking.Id,
            booking.PublicCode,
            StatusValue(booking.Status),
            SourceValue(booking.Source),
            PaymentMethodValue(booking.PaymentMethod),
            CollectedByValue(booking.CollectedBy),
            DispatchModeValue(booking.DispatchMode),
            booking.RouteProductId,
            booking.RouteProduct.TitleEn,
            booking.TravelDate,
            booking.PickupTime,
            booking.PickupAtUtc,
            booking.PickupText,
            booking.DropoffText,
            booking.VehicleClassId,
            booking.VehicleClass.Code,
            booking.VehicleClass.NameEn,
            booking.Pax,
            booking.FlightNumber,
            booking.Notes,
            booking.AdminNotes,
            booking.ContactName,
            booking.ContactEmail,
            booking.ContactPhone,
            booking.Locale,
            booking.TotalTetri,
            booking.CommissionPct,
            booking.StatusChangedAtUtc,
            booking.Driver is null
                ? null
                : new AdminBookingDriverResponse(
                    booking.Driver.Id,
                    booking.Driver.DisplayName,
                    booking.Driver.User?.PhoneNumber,
                    booking.Driver.Photo),
            booking.AddOns
                .OrderBy(item => item.Id)
                .Select(item => new AdminBookingAddOnResponse(
                    item.AddOnId,
                    item.AddOn.Code,
                    item.AddOn.NameEn,
                    item.PriceTetri))
                .ToList(),
            transitions.Select(transition => new AdminBookingTransitionResponse(
                transition.Id,
                transition.FromStatus is { } fromStatus ? StatusValue(fromStatus) : null,
                StatusValue(transition.ToStatus),
                ActorTypeValue(transition.ActorType),
                transition.ActorId,
                ActorName(transition, adminNames, driverNames),
                transition.Note,
                transition.RefundTetri,
                transition.AtUtc))
                .ToList(),
            offers,
            reassignmentDrivers,
            canCancelAsTraveler,
            canCancelAsDriver,
            refundQuoteTetri);
    }

    private static string? ActorName(
        BookingStateTransition transition,
        IReadOnlyDictionary<long, string?> adminNames,
        IReadOnlyDictionary<long, string> driverNames)
    {
        if (transition.ActorId is not { } actorId)
        {
            return null;
        }

        return transition.ActorType switch
        {
            BookingActorType.Admin when adminNames.TryGetValue(actorId, out var name) => name,
            BookingActorType.Driver when driverNames.TryGetValue(actorId, out var name) => name,
            _ => null,
        };
    }

    private static IResult SubmissionFailure(BookingSubmissionResult result) => result.Outcome switch
    {
        BookingSubmissionOutcome.QuoteUnavailable => result.QuoteResult!.Error switch
        {
            BookingQuoteError.RouteUnavailable => TypedResults.Problem(
                title: "Route is unavailable.", statusCode: StatusCodes.Status404NotFound),
            BookingQuoteError.VehicleClassUnavailable => TypedResults.Problem(
                title: "Vehicle class is unavailable.", statusCode: StatusCodes.Status422UnprocessableEntity),
            BookingQuoteError.PassengerCountUnsupported => TypedResults.Problem(
                title: "Passenger count is not supported.", statusCode: StatusCodes.Status422UnprocessableEntity),
            BookingQuoteError.AddOnsUnavailable => TypedResults.Problem(
                title: "One or more add-ons are unavailable.",
                detail: $"Unavailable add-on codes: {string.Join(", ", result.QuoteResult.UnavailableCodes)}.",
                statusCode: StatusCodes.Status422UnprocessableEntity),
            _ => throw new InvalidOperationException("The quote service returned an incomplete result."),
        },
        BookingSubmissionOutcome.NoEligibleDrivers => Conflict(
            "No driver is currently available.",
            "Choose another date, vehicle class, or direct driver."),
        _ => throw new InvalidOperationException($"Unexpected manual booking outcome '{result.Outcome}'."),
    };

    private static BookingActor AdminActor(ICurrentActor currentActor) =>
        BookingActor.ForAdmin(currentActor.UserId
            ?? throw new InvalidOperationException("The admin access token has no user id."));

    private static IResult Conflict(string title, string detail) => TypedResults.Problem(
        title: title,
        detail: detail,
        statusCode: StatusCodes.Status409Conflict);

    private static void NoStore(HttpResponse response) => response.Headers.CacheControl = "no-store";

    public static bool TryParseStatus(string value, out BookingStatus status)
    {
        status = value switch
        {
            "pending_payment" => BookingStatus.PendingPayment,
            "pending_confirmation" => BookingStatus.PendingConfirmation,
            "confirmed" => BookingStatus.Confirmed,
            "declined" => BookingStatus.Declined,
            "expired" => BookingStatus.Expired,
            "abandoned" => BookingStatus.Abandoned,
            "cancelled_by_traveler" => BookingStatus.CancelledByTraveler,
            "cancelled_by_driver" => BookingStatus.CancelledByDriver,
            "completed" => BookingStatus.Completed,
            _ => 0,
        };
        return status != 0;
    }

    private static string StatusValue(BookingStatus status) => status switch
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

    private static string SourceValue(BookingSource source) => source switch
    {
        BookingSource.Web => "web",
        BookingSource.Manual => "manual",
        _ => throw new ArgumentOutOfRangeException(nameof(source), source, null),
    };

    private static string PaymentMethodValue(PaymentMethod paymentMethod) => paymentMethod switch
    {
        PaymentMethod.Online => "online",
        PaymentMethod.Offline => "offline",
        _ => throw new ArgumentOutOfRangeException(nameof(paymentMethod), paymentMethod, null),
    };

    private static string CollectedByValue(CollectedBy collectedBy) => collectedBy switch
    {
        CollectedBy.Platform => "platform",
        CollectedBy.Driver => "driver",
        _ => throw new ArgumentOutOfRangeException(nameof(collectedBy), collectedBy, null),
    };

    private static string DispatchModeValue(DispatchMode dispatchMode) => dispatchMode switch
    {
        DispatchMode.Direct => "direct",
        DispatchMode.Broadcast => "broadcast",
        _ => throw new ArgumentOutOfRangeException(nameof(dispatchMode), dispatchMode, null),
    };

    private static string ActorTypeValue(BookingActorType actorType) => actorType switch
    {
        BookingActorType.System => "system",
        BookingActorType.Traveler => "traveler",
        BookingActorType.Driver => "driver",
        BookingActorType.Admin => "admin",
        _ => throw new ArgumentOutOfRangeException(nameof(actorType), actorType, null),
    };

    private static string OfferStatusValue(DispatchOfferStatus status) => status switch
    {
        DispatchOfferStatus.Pending => "pending",
        DispatchOfferStatus.Confirmed => "confirmed",
        DispatchOfferStatus.Declined => "declined",
        DispatchOfferStatus.Superseded => "superseded",
        DispatchOfferStatus.Expired => "expired",
        DispatchOfferStatus.SendFailed => "send_failed",
        _ => throw new ArgumentOutOfRangeException(nameof(status), status, null),
    };
}
