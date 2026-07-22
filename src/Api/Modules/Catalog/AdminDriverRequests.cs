using FluentValidation;

namespace Api.Modules.Catalog;

public record SaveDriverRequest(
    string DisplayName,
    string? BioEn,
    string[] Languages,
    string? Photo,
    decimal? CommissionPctOverride);

public record ChangeDriverStatusRequest(string Status);

public record SetDriverChecksRequest(bool InterviewDone, bool PriceMatrixSignedOff);

public record SaveVehicleRequest(
    long VehicleClassId,
    string Make,
    string Model,
    int Year,
    string Plate,
    int Seats,
    string[] Photos);

public record AddDriverDocumentRequest(string Type, string FileKey);

public record ReviewDriverDocumentRequest(string Status);

/// <summary>
/// Binds a driver record to an account the driver registered and verified
/// themselves. The platform never creates driver credentials, so this carries an
/// existing address rather than a password.
/// </summary>
public record LinkDriverAccountRequest(string Email, string Phone);

public sealed class LinkDriverAccountRequestValidator : AbstractValidator<LinkDriverAccountRequest>
{
    public LinkDriverAccountRequestValidator()
    {
        RuleFor(x => x.Email).NotEmpty().EmailAddress().MaximumLength(256);
        RuleFor(x => x.Phone).NotEmpty().MaximumLength(32);
    }
}

public sealed class SaveDriverRequestValidator : AbstractValidator<SaveDriverRequest>
{
    public SaveDriverRequestValidator()
    {
        RuleFor(x => x.DisplayName).NotEmpty().MaximumLength(128);
        RuleFor(x => x.BioEn).MaximumLength(2048);
        RuleFor(x => x.Languages).NotNull();
        RuleForEach(x => x.Languages).NotEmpty().MaximumLength(16);
        RuleFor(x => x.Photo).MaximumLength(256);
        RuleFor(x => x.CommissionPctOverride).InclusiveBetween(0, 100)
            .When(x => x.CommissionPctOverride is not null);
    }
}

public sealed class ChangeDriverStatusRequestValidator : AbstractValidator<ChangeDriverStatusRequest>
{
    public ChangeDriverStatusRequestValidator()
    {
        RuleFor(x => x.Status)
            .Must(status => AdminDriverEndpoints.TryParseDriverStatus(status, out _))
            .WithMessage("Status must be one of: applied, vetting, active, suspended, offboarded.");
    }
}

public sealed class SaveVehicleRequestValidator : AbstractValidator<SaveVehicleRequest>
{
    public SaveVehicleRequestValidator()
    {
        RuleFor(x => x.VehicleClassId).GreaterThan(0);
        RuleFor(x => x.Make).NotEmpty().MaximumLength(64);
        RuleFor(x => x.Model).NotEmpty().MaximumLength(64);
        RuleFor(x => x.Year).InclusiveBetween(1990, 2100);
        RuleFor(x => x.Plate).NotEmpty().MaximumLength(16);
        RuleFor(x => x.Seats).InclusiveBetween(1, 20);
        RuleFor(x => x.Photos).NotNull();
        RuleForEach(x => x.Photos).NotEmpty().MaximumLength(256);
    }
}

public sealed class AddDriverDocumentRequestValidator : AbstractValidator<AddDriverDocumentRequest>
{
    public AddDriverDocumentRequestValidator()
    {
        RuleFor(x => x.Type)
            .Must(type => AdminDriverEndpoints.TryParseDocumentType(type, out _))
            .WithMessage(
                "Type must be one of: identity_document, driving_licence, vehicle_registration, "
                + "vehicle_insurance, vehicle_photo, agreement.");
        RuleFor(x => x.FileKey).NotEmpty().MaximumLength(256);
    }
}

public sealed class ReviewDriverDocumentRequestValidator : AbstractValidator<ReviewDriverDocumentRequest>
{
    public ReviewDriverDocumentRequestValidator()
    {
        RuleFor(x => x.Status)
            .Must(status => status is "approved" or "rejected")
            .WithMessage("Status must be 'approved' or 'rejected'.");
    }
}
