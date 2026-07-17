using Api.Domain;
using FluentValidation;

namespace Api.Modules.Ops;

/// <summary>A trip the route catalog does not cover, described by the traveler.</summary>
public sealed record CustomTripRequestSubmission(
    string Name,
    string Email,
    string Phone,
    string Description,
    DateOnly? DateFrom,
    DateOnly? DateTo,
    int? Pax,
    int? BudgetTetri,
    string TurnstileToken);

public sealed class CustomTripRequestSubmissionValidator
    : AbstractValidator<CustomTripRequestSubmission>
{
    public CustomTripRequestSubmissionValidator(TimeProvider timeProvider)
    {
        RuleFor(request => request.Name).NotEmpty().MaximumLength(128);
        RuleFor(request => request.Email).NotEmpty().EmailAddress().MaximumLength(320);
        RuleFor(request => request.Phone).NotEmpty().MaximumLength(32);
        RuleFor(request => request.Description).NotEmpty().MaximumLength(4000);
        RuleFor(request => request.Pax).InclusiveBetween(1, 50).When(request => request.Pax.HasValue);
        RuleFor(request => request.BudgetTetri)
            .GreaterThan(0)
            .When(request => request.BudgetTetri.HasValue);
        RuleFor(request => request.DateFrom)
            .GreaterThanOrEqualTo(_ => Today(timeProvider))
            .When(request => request.DateFrom.HasValue)
            .WithMessage("Travel dates cannot be in the past.");
        RuleFor(request => request.DateTo)
            .GreaterThanOrEqualTo(_ => Today(timeProvider))
            .When(request => request.DateTo.HasValue)
            .WithMessage("Travel dates cannot be in the past.");
        RuleFor(request => request.DateTo)
            .GreaterThanOrEqualTo(request => request.DateFrom!.Value)
            .When(request => request.DateFrom.HasValue && request.DateTo.HasValue)
            .WithMessage("The last travel date cannot fall before the first.");
        RuleFor(request => request.TurnstileToken).NotEmpty().MaximumLength(2048);
    }

    /// <summary>Trips run on Georgian local time, so "today" is measured there.</summary>
    private static DateOnly Today(TimeProvider timeProvider) => DateOnly.FromDateTime(
        TimeZoneInfo.ConvertTimeFromUtc(timeProvider.GetUtcNow().UtcDateTime, TbilisiTime.Zone));
}

/// <summary>A "drive with us" submission, before any vetting has happened.</summary>
public sealed record DriverApplicationSubmission(
    string Name,
    string Email,
    string Phone,
    string City,
    string VehicleDesc,
    string Languages,
    string TurnstileToken);

public sealed class DriverApplicationSubmissionValidator
    : AbstractValidator<DriverApplicationSubmission>
{
    public DriverApplicationSubmissionValidator()
    {
        RuleFor(request => request.Name).NotEmpty().MaximumLength(128);
        RuleFor(request => request.Email).NotEmpty().EmailAddress().MaximumLength(320);
        RuleFor(request => request.Phone).NotEmpty().MaximumLength(32);
        RuleFor(request => request.City).NotEmpty().MaximumLength(128);
        RuleFor(request => request.VehicleDesc).NotEmpty().MaximumLength(512);
        RuleFor(request => request.Languages).NotEmpty().MaximumLength(256);
        RuleFor(request => request.TurnstileToken).NotEmpty().MaximumLength(2048);
    }
}
