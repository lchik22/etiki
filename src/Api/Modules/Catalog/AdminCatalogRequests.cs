using FluentValidation;

namespace Api.Modules.Catalog;

public record SavePlaceRequest(
    string Slug,
    string NameEn,
    string Region,
    double? Lat,
    double? Lng,
    string[] Tags,
    int? OpenMonthFrom,
    int? OpenMonthTo,
    string? HoursNote,
    bool FourWdRequired,
    string? DescriptionEn,
    string[] Photos);

public record SaveRouteRequest(
    string Slug,
    string TitleEn,
    string SummaryEn,
    string Type,
    decimal DurationHours,
    int? ActiveMonthFrom,
    int? ActiveMonthTo,
    long DeparturePlaceId,
    bool Published);

/// <summary>One stop in a full-route replacement; order is the array position.</summary>
public record RouteStopItem(long PlaceId, int StayMinutes, string? NoteEn);

public record ReplaceRouteStopsRequest(RouteStopItem[] Stops);

public record RoutePriceItem(long VehicleClassId, int PriceTetri);

/// <summary>The complete price row for a route; classes absent here lose their price.</summary>
public record ReplaceRoutePricesRequest(RoutePriceItem[] Prices);

public record SaveAddOnRequest(string Code, string NameEn, int PriceTetri, bool Active);

public sealed class SavePlaceRequestValidator : AbstractValidator<SavePlaceRequest>
{
    public SavePlaceRequestValidator()
    {
        RuleFor(x => x.Slug).NotEmpty().MaximumLength(128)
            .Matches("^[a-z0-9]+(?:-[a-z0-9]+)*$")
            .WithMessage("Slug must be lowercase words separated by single hyphens.");
        RuleFor(x => x.NameEn).NotEmpty().MaximumLength(256);
        RuleFor(x => x.Region).NotEmpty().MaximumLength(128);
        RuleFor(x => x.Lat).InclusiveBetween(-90, 90).When(x => x.Lat is not null);
        RuleFor(x => x.Lng).InclusiveBetween(-180, 180).When(x => x.Lng is not null);
        RuleFor(x => x.Tags).NotNull();
        RuleForEach(x => x.Tags).NotEmpty().MaximumLength(64);
        // Seasons may wrap the new year (e.g. open November through March), so
        // "from" is not required to precede "to".
        RuleFor(x => x.OpenMonthFrom).InclusiveBetween(1, 12).When(x => x.OpenMonthFrom is not null);
        RuleFor(x => x.OpenMonthTo).InclusiveBetween(1, 12).When(x => x.OpenMonthTo is not null);
        RuleFor(x => x.HoursNote).MaximumLength(512);
        RuleFor(x => x.DescriptionEn).MaximumLength(8000);
        RuleFor(x => x.Photos).NotNull();
        RuleForEach(x => x.Photos).NotEmpty().MaximumLength(256);
    }
}

public sealed class SaveRouteRequestValidator : AbstractValidator<SaveRouteRequest>
{
    public SaveRouteRequestValidator()
    {
        RuleFor(x => x.Slug).NotEmpty().MaximumLength(128)
            .Matches("^[a-z0-9]+(?:-[a-z0-9]+)*$")
            .WithMessage("Slug must be lowercase words separated by single hyphens.");
        RuleFor(x => x.TitleEn).NotEmpty().MaximumLength(256);
        RuleFor(x => x.SummaryEn).NotEmpty().MaximumLength(2048);
        RuleFor(x => x.Type)
            .Must(type => AdminCatalogEndpoints.TryParseRouteType(type, out _))
            .WithMessage("Type must be 'transfer' or 'day_trip'.");
        RuleFor(x => x.DurationHours).GreaterThan(0).LessThanOrEqualTo(168);
        RuleFor(x => x.ActiveMonthFrom).InclusiveBetween(1, 12).When(x => x.ActiveMonthFrom is not null);
        RuleFor(x => x.ActiveMonthTo).InclusiveBetween(1, 12).When(x => x.ActiveMonthTo is not null);
        RuleFor(x => x.DeparturePlaceId).GreaterThan(0);
    }
}

public sealed class ReplaceRouteStopsRequestValidator : AbstractValidator<ReplaceRouteStopsRequest>
{
    public ReplaceRouteStopsRequestValidator()
    {
        RuleFor(x => x.Stops).NotNull();
        RuleFor(x => x.Stops).Must(stops => stops.Length <= 50)
            .WithMessage("A route cannot have more than 50 stops.");
        RuleForEach(x => x.Stops).ChildRules(stop =>
        {
            stop.RuleFor(x => x.PlaceId).GreaterThan(0);
            stop.RuleFor(x => x.StayMinutes).InclusiveBetween(0, 1440);
            stop.RuleFor(x => x.NoteEn).MaximumLength(512);
        });
    }
}

public sealed class ReplaceRoutePricesRequestValidator : AbstractValidator<ReplaceRoutePricesRequest>
{
    public ReplaceRoutePricesRequestValidator()
    {
        RuleFor(x => x.Prices).NotNull();
        RuleFor(x => x.Prices)
            .Must(prices => prices.Select(p => p.VehicleClassId).Distinct().Count() == prices.Length)
            .WithMessage("Each vehicle class may appear only once.");
        RuleForEach(x => x.Prices).ChildRules(price =>
        {
            price.RuleFor(x => x.VehicleClassId).GreaterThan(0);
            price.RuleFor(x => x.PriceTetri).GreaterThan(0);
        });
    }
}

public sealed class SaveAddOnRequestValidator : AbstractValidator<SaveAddOnRequest>
{
    public SaveAddOnRequestValidator()
    {
        RuleFor(x => x.Code).NotEmpty().MaximumLength(64)
            .Matches("^[a-z0-9]+(?:[_-][a-z0-9]+)*$")
            .WithMessage("Code must be lowercase words separated by single hyphens or underscores.");
        RuleFor(x => x.NameEn).NotEmpty().MaximumLength(256);
        RuleFor(x => x.PriceTetri).GreaterThanOrEqualTo(0);
    }
}
