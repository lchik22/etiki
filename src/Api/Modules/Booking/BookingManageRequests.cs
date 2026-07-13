using FluentValidation;

namespace Api.Modules.Booking;

public sealed record BookingManageTokenRequest(string Token);

public sealed class BookingManageTokenRequestValidator : AbstractValidator<BookingManageTokenRequest>
{
    public BookingManageTokenRequestValidator()
    {
        RuleFor(request => request.Token).NotEmpty().MaximumLength(4096);
    }
}

public sealed record BookingManageAddOnResponse(string Name, int PriceTetri);

public sealed record BookingManageDriverResponse(
    string DisplayName,
    string? Photo,
    string? Phone,
    string? VehicleMake,
    string? VehicleModel,
    int? VehicleYear,
    string? VehiclePlate);

public sealed record BookingManageViewResponse(
    string PublicCode,
    string Status,
    string RouteTitle,
    DateOnly TravelDate,
    TimeOnly PickupTime,
    string PickupText,
    string? DropoffText,
    string VehicleClassName,
    int Pax,
    IReadOnlyList<BookingManageAddOnResponse> AddOns,
    int TotalTetri,
    BookingManageDriverResponse? Driver,
    bool CanCancel,
    int? CancellationRefundTetri,
    string? CancelToken);

public sealed record BookingManageCancelResponse(
    string PublicCode,
    string Status,
    int RefundTetri);
