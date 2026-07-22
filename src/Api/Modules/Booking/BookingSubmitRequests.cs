using Api.Domain;
using FluentValidation;

namespace Api.Modules.Booking;

public sealed record BookingSubmitRequest(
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
    string ContactName,
    string ContactEmail,
    string ContactPhone,
    string Locale,
    string DispatchMode,
    long? DirectDriverId,
    bool AcceptedTermsAndPrivacy,
    string TurnstileToken);

public sealed class BookingSubmitRequestValidator : AbstractValidator<BookingSubmitRequest>
{
    private const string SlugPattern = "^[a-z0-9]+(?:-[a-z0-9]+)*$";
    private const string CodePattern = "^[a-z0-9]+(?:[_-][a-z0-9]+)*$";

    public BookingSubmitRequestValidator(BookingPickupWindow pickupWindow)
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
        RuleFor(request => request.ContactName).NotEmpty().MaximumLength(128);
        RuleFor(request => request.ContactEmail).NotEmpty().EmailAddress().MaximumLength(320);
        RuleFor(request => request.ContactPhone).NotEmpty().MaximumLength(32);
        RuleFor(request => request.Locale)
            .NotEmpty()
            .Equal("en")
            .WithMessage("Locale must be 'en'.");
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
        RuleFor(request => request.AcceptedTermsAndPrivacy)
            .Equal(true)
            .WithMessage("Terms and privacy consent is required.");
        RuleFor(request => request.TurnstileToken).NotEmpty().MaximumLength(2048);
        RuleFor(request => request).Custom((request, context) =>
        {
            BookingQuoteRequestValidator.AddPickupWindowFailure(
                pickupWindow.Evaluate(request.TravelDate, request.PickupTime), context);
        });
    }
}

public static class BookingRequestValues
{
    public static bool TryParseDispatchMode(string? value) => value is "direct" or "broadcast";

    public static DispatchMode ParseDispatchMode(string value) => value switch
    {
        "direct" => Api.Domain.DispatchMode.Direct,
        "broadcast" => Api.Domain.DispatchMode.Broadcast,
        _ => throw new ArgumentOutOfRangeException(nameof(value), value, null),
    };
}

public sealed record BookingSubmitResponse(
    string PublicCode,
    string Status,
    int TotalTetri,
    string CheckoutUrl);
