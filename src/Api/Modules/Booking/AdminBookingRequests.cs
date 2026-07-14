using FluentValidation;

namespace Api.Modules.Booking;

public sealed record AdminManualBookingRequest(
    string RouteSlug,
    DateOnly TravelDate,
    TimeOnly PickupTime,
    string PickupText,
    string? DropoffText,
    string VehicleClassCode,
    int Pax,
    string[] AddOnCodes,
    string? FlightNumber,
    string? Notes,
    string? AdminNotes,
    string ContactName,
    string ContactEmail,
    string ContactPhone,
    string DispatchMode,
    long? DirectDriverId);

public sealed record AdminReassignBookingRequest(long DriverId);

public sealed record AdminCancelBookingRequest(
    string Cause,
    string Reason,
    int? RefundOverrideTetri);

public sealed class AdminManualBookingRequestValidator : AbstractValidator<AdminManualBookingRequest>
{
    private const string SlugPattern = "^[a-z0-9]+(?:-[a-z0-9]+)*$";
    private const string CodePattern = "^[a-z0-9]+(?:[_-][a-z0-9]+)*$";

    public AdminManualBookingRequestValidator(BookingPickupWindow pickupWindow)
    {
        RuleFor(request => request.RouteSlug).NotEmpty().MaximumLength(128).Matches(SlugPattern);
        RuleFor(request => request.PickupText).NotEmpty().MaximumLength(512);
        RuleFor(request => request.DropoffText).MaximumLength(512);
        RuleFor(request => request.VehicleClassCode)
            .NotEmpty()
            .MaximumLength(32)
            .Matches(CodePattern);
        RuleFor(request => request.Pax).InclusiveBetween(1, 50);
        RuleFor(request => request.AddOnCodes)
            .Cascade(CascadeMode.Stop)
            .NotNull()
            .Must(codes => codes.Length <= 20)
            .WithMessage("A booking cannot contain more than 20 add-ons.")
            .Must(codes => codes.Distinct(StringComparer.Ordinal).Count() == codes.Length)
            .WithMessage("Each add-on may appear only once.");
        RuleForEach(request => request.AddOnCodes)
            .NotEmpty()
            .MaximumLength(64)
            .Matches(CodePattern);
        RuleFor(request => request.FlightNumber).MaximumLength(16);
        RuleFor(request => request.Notes).MaximumLength(2048);
        RuleFor(request => request.AdminNotes).MaximumLength(2048);
        RuleFor(request => request.ContactName).NotEmpty().MaximumLength(128);
        RuleFor(request => request.ContactEmail).NotEmpty().EmailAddress().MaximumLength(320);
        RuleFor(request => request.ContactPhone).NotEmpty().MaximumLength(32);
        RuleFor(request => request.DispatchMode)
            .Must(BookingRequestValues.TryParseDispatchMode)
            .WithMessage("Dispatch mode must be 'direct' or 'broadcast'.");
        RuleFor(request => request.DirectDriverId)
            .NotNull()
            .GreaterThan(0)
            .When(request => request.DispatchMode == "direct");
        RuleFor(request => request.DirectDriverId)
            .Null()
            .When(request => request.DispatchMode == "broadcast");
        RuleFor(request => request).Custom((request, context) =>
        {
            BookingQuoteRequestValidator.AddPickupWindowFailure(
                pickupWindow.Evaluate(request.TravelDate, request.PickupTime), context);
        });
    }
}

public sealed class AdminReassignBookingRequestValidator : AbstractValidator<AdminReassignBookingRequest>
{
    public AdminReassignBookingRequestValidator()
    {
        RuleFor(request => request.DriverId).GreaterThan(0);
    }
}

public sealed class AdminCancelBookingRequestValidator : AbstractValidator<AdminCancelBookingRequest>
{
    public AdminCancelBookingRequestValidator()
    {
        RuleFor(request => request.Cause)
            .Must(cause => cause is "traveler" or "driver")
            .WithMessage("Cause must be 'traveler' or 'driver'.");
        RuleFor(request => request.Reason).NotEmpty().MaximumLength(1024);
        RuleFor(request => request.RefundOverrideTetri)
            .GreaterThanOrEqualTo(0)
            .When(request => request.RefundOverrideTetri is not null);
        RuleFor(request => request.RefundOverrideTetri)
            .Null()
            .When(request => request.Cause == "driver")
            .WithMessage("Driver-caused cancellation always refunds the full booking total.");
    }
}
