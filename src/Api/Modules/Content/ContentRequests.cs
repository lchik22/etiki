using Api.Domain;
using FluentValidation;

namespace Api.Modules.Content;

public sealed record SaveContentPageRequest(
    string Slug,
    string Locale,
    string Kind,
    string Title,
    string BodyMarkdown,
    string? SeoTitle,
    string? SeoDescription);

public sealed class SaveContentPageRequestValidator : AbstractValidator<SaveContentPageRequest>
{
    private const string SlugPattern = "^[a-z0-9]+(?:-[a-z0-9]+)*$";

    public SaveContentPageRequestValidator()
    {
        RuleFor(request => request.Slug)
            .NotEmpty()
            .MaximumLength(128)
            .Matches(SlugPattern)
            .WithMessage("Slug must be lowercase words separated by single hyphens.");
        RuleFor(request => request.Locale)
            .NotEmpty()
            .Must(ContentValues.IsSupportedLocale)
            .WithMessage("Locale must be 'en'.");
        RuleFor(request => request.Kind)
            .Must(value => ContentValues.TryParseKind(value, out _))
            .WithMessage("Kind must be 'page' or 'guide'.");
        RuleFor(request => request.Title).NotEmpty().MaximumLength(256);
        RuleFor(request => request.BodyMarkdown).NotEmpty().MaximumLength(100_000);
        RuleFor(request => request.SeoTitle).MaximumLength(256);
        RuleFor(request => request.SeoDescription).MaximumLength(512);
    }
}

public sealed record RenderMarkdownRequest(string BodyMarkdown);

public sealed class RenderMarkdownRequestValidator : AbstractValidator<RenderMarkdownRequest>
{
    public RenderMarkdownRequestValidator()
    {
        RuleFor(request => request.BodyMarkdown).NotNull().MaximumLength(100_000);
    }
}

/// <summary>
/// The wire vocabulary for content. Kinds and statuses cross the API as
/// lowercase names rather than numbers, so a stored enum can be renumbered
/// without breaking a client.
/// </summary>
public static class ContentValues
{
    /// <summary>Locales the public site serves; mirrors the frontend's locale list.</summary>
    private static readonly string[] SupportedLocales = ["en"];

    public static bool IsSupportedLocale(string? value) =>
        value is not null && SupportedLocales.Contains(value);

    public static bool TryParseKind(string? value, out ContentPageKind kind)
    {
        switch (value)
        {
            case "page":
                kind = ContentPageKind.Page;
                return true;
            case "guide":
                kind = ContentPageKind.Guide;
                return true;
            default:
                kind = default;
                return false;
        }
    }

    public static string KindValue(ContentPageKind kind) => kind switch
    {
        ContentPageKind.Page => "page",
        ContentPageKind.Guide => "guide",
        _ => throw new ArgumentOutOfRangeException(nameof(kind), kind, null),
    };

    public static string StatusValue(ContentPageStatus status) => status switch
    {
        ContentPageStatus.Draft => "draft",
        ContentPageStatus.Published => "published",
        _ => throw new ArgumentOutOfRangeException(nameof(status), status, null),
    };
}

public sealed record AdminContentPageResponse(
    long Id,
    string Slug,
    string Locale,
    string Kind,
    string Title,
    string BodyMarkdown,
    string Status,
    string? SeoTitle,
    string? SeoDescription,
    DateTime? PublishedAtUtc,
    DateTime UpdatedAtUtc);

public sealed record AdminContentPageSummaryResponse(
    long Id,
    string Slug,
    string Locale,
    string Kind,
    string Title,
    string Status,
    DateTime? PublishedAtUtc,
    DateTime UpdatedAtUtc);

public sealed record ContentPageResponse(
    string Slug,
    string Locale,
    string Kind,
    string Title,
    string BodyHtml,
    string? SeoTitle,
    string? SeoDescription,
    DateTime? PublishedAtUtc,
    DateTime UpdatedAtUtc);

public sealed record GuideSummaryResponse(
    string Slug,
    string Title,
    string? SeoDescription,
    DateTime? PublishedAtUtc);

public sealed record RenderedMarkdownResponse(string BodyHtml);
