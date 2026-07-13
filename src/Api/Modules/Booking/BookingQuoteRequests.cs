using FluentValidation;

namespace Api.Modules.Booking;

public sealed record BookingQuoteRequest(
    string RouteSlug,
    string VehicleClassCode,
    string[] AddOnCodes);

public sealed class BookingQuoteRequestValidator : AbstractValidator<BookingQuoteRequest>
{
    private const string CodePattern = "^[a-z0-9]+(?:[_-][a-z0-9]+)*$";

    public BookingQuoteRequestValidator()
    {
        RuleFor(request => request.RouteSlug)
            .NotEmpty()
            .MaximumLength(128)
            .Matches("^[a-z0-9]+(?:-[a-z0-9]+)*$");
        RuleFor(request => request.VehicleClassCode)
            .NotEmpty()
            .MaximumLength(32)
            .Matches(CodePattern);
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
    }
}

public sealed record BookingQuoteAddOnResponse(string Code, string NameEn, int PriceTetri);

public sealed record BookingQuoteResponse(
    string RouteSlug,
    string RouteTitleEn,
    string VehicleClassCode,
    string VehicleClassNameEn,
    int RoutePriceTetri,
    IReadOnlyList<BookingQuoteAddOnResponse> AddOns,
    int TotalTetri);
