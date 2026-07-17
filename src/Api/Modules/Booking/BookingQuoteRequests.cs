using FluentValidation;

namespace Api.Modules.Booking;

public sealed record BookingQuoteRequest(
    string RouteSlug,
    DateOnly TravelDate,
    TimeOnly PickupTime,
    string VehicleClassCode,
    int Pax,
    string[] AddOnCodes);

public sealed class BookingQuoteRequestValidator : AbstractValidator<BookingQuoteRequest>
{
    private const string CodePattern = "^[a-z0-9]+(?:[_-][a-z0-9]+)*$";

    public BookingQuoteRequestValidator(BookingPickupWindow pickupWindow)
    {
        RuleFor(request => request.RouteSlug)
            .NotEmpty()
            .MaximumLength(128)
            .Matches("^[a-z0-9]+(?:-[a-z0-9]+)*$");
        RuleFor(request => request.VehicleClassCode)
            .NotEmpty()
            .MaximumLength(32)
            .Matches(CodePattern);
        RuleFor(request => request.Pax).InclusiveBetween(1, 50);
        RuleFor(request => request.AddOnCodes)
            .Cascade(CascadeMode.Stop)
            .NotNull()
            .Must(codes => codes.Length <= 20)
            .WithMessage("A quote cannot contain more than 20 add-ons.")
            .Must(codes => codes.Distinct(StringComparer.Ordinal).Count() == codes.Length)
            .WithMessage("Each add-on may appear only once.");
        RuleForEach(request => request.AddOnCodes)
            .NotEmpty()
            .MaximumLength(64)
            .Matches(CodePattern);
        RuleFor(request => request).Custom((request, context) =>
        {
            AddPickupWindowFailure(pickupWindow.Evaluate(request.TravelDate, request.PickupTime), context);
        });
    }

    internal static void AddPickupWindowFailure<T>(
        PickupWindowResult result,
        ValidationContext<T> context)
    {
        if (result == PickupWindowResult.TooSoon)
        {
            context.AddFailure(nameof(BookingQuoteRequest.PickupTime),
                "Pickup must satisfy the minimum booking lead time.");
        }
        else if (result == PickupWindowResult.TooFar)
        {
            context.AddFailure(nameof(BookingQuoteRequest.TravelDate),
                "Pickup is beyond the maximum booking horizon.");
        }
    }
}

/// <summary>
/// Booking bounds the public date picker mirrors so travelers are not offered
/// dates the server will reject, plus the published cancellation policy. The
/// submitted pickup instant is re-validated against the same constants, which
/// remain authoritative.
/// </summary>
public sealed record BookingOptionsResponse(
    int MinLeadTimeHours,
    int MaxBookingHorizonDays,
    DateOnly EarliestTravelDate,
    DateOnly LatestTravelDate,
    BookingCancellationPolicyResponse CancellationPolicy);

/// <summary>
/// The traveler-cancellation refund tiers, measured in notice before pickup and
/// applying from <see cref="BookingStatus.Confirmed"/>. Published so the public
/// cancellation page states the thresholds <see cref="BookingRefundCalculator"/>
/// actually applies rather than a separately maintained copy of them.
/// Cancellation before a driver confirms always refunds in full and is an
/// invariant of the state machine rather than a tunable, so it is not listed.
/// </summary>
public sealed record BookingCancellationPolicyResponse(
    int FullRefundHours,
    int PartialRefundHours,
    int PartialRefundPct);

public sealed record BookingQuoteAddOnResponse(string Code, string NameEn, int PriceTetri);

public sealed record BookingQuoteResponse(
    string RouteSlug,
    string RouteTitleEn,
    string VehicleClassCode,
    string VehicleClassNameEn,
    int RoutePriceTetri,
    IReadOnlyList<BookingQuoteAddOnResponse> AddOns,
    int TotalTetri);
