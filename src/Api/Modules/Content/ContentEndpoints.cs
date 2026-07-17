using System.Text;
using Api.Domain;
using Api.Infrastructure;
using Microsoft.EntityFrameworkCore;

namespace Api.Modules.Content;

public static class ContentEndpoints
{
    public static IEndpointRouteBuilder MapContentEndpoints(this IEndpointRouteBuilder app)
    {
        app.MapGet("/api/v1/content/{slug}", GetPage);
        app.MapGet("/api/v1/guides", ListGuides);

        // Single-URL sitemap stub: proves the public-site proxy chain end to end.
        // Entries become database-generated once published catalog and content
        // records exist.
        app.MapGet("/api/v1/sitemap.xml", (IConfiguration config) =>
        {
            var baseUrl = (config["App:PublicBaseUrl"] ?? "http://localhost:4200").TrimEnd('/');
            var xml = $"""
                <?xml version="1.0" encoding="UTF-8"?>
                <urlset xmlns="http://www.sitemaps.org/schemas/sitemap/0.9">
                  <url><loc>{baseUrl}/en</loc></url>
                </urlset>
                """;
            return Results.Text(xml, "application/xml", Encoding.UTF8);
        });

        return app;
    }

    /// <summary>
    /// One published page in one language. Drafts are indistinguishable from
    /// pages that do not exist, so an unpublished slug cannot be discovered by
    /// guessing it.
    /// </summary>
    private static async Task<IResult> GetPage(
        string slug,
        string? locale,
        AppDbContext db,
        MarkdownRenderer markdown,
        CancellationToken cancellationToken)
    {
        var requestedLocale = locale ?? DefaultLocale;
        if (!ContentValues.IsSupportedLocale(requestedLocale))
        {
            return NotFound();
        }

        var page = await db.ContentPages
            .AsNoTracking()
            .SingleOrDefaultAsync(
                row => row.Slug == slug
                    && row.Locale == requestedLocale
                    && row.Status == ContentPageStatus.Published,
                cancellationToken);

        return page is null
            ? NotFound()
            : TypedResults.Ok(new ContentPageResponse(
                page.Slug,
                page.Locale,
                ContentValues.KindValue(page.Kind),
                page.Title,
                markdown.ToHtml(page.BodyMarkdown),
                page.SeoTitle,
                page.SeoDescription,
                page.PublishedAtUtc,
                page.UpdatedAtUtc));
    }

    /// <summary>Published guides, newest first; the list carries no bodies.</summary>
    private static async Task<IResult> ListGuides(
        string? locale,
        AppDbContext db,
        CancellationToken cancellationToken)
    {
        var requestedLocale = locale ?? DefaultLocale;
        if (!ContentValues.IsSupportedLocale(requestedLocale))
        {
            return TypedResults.Ok(Array.Empty<GuideSummaryResponse>());
        }

        var guides = await db.ContentPages
            .AsNoTracking()
            .Where(row => row.Kind == ContentPageKind.Guide
                && row.Locale == requestedLocale
                && row.Status == ContentPageStatus.Published)
            .OrderByDescending(row => row.PublishedAtUtc)
            .ThenBy(row => row.Id)
            .Select(row => new GuideSummaryResponse(
                row.Slug,
                row.Title,
                row.SeoDescription,
                row.PublishedAtUtc))
            .ToListAsync(cancellationToken);

        return TypedResults.Ok(guides);
    }

    private const string DefaultLocale = "en";

    private static IResult NotFound() => TypedResults.Problem(
        title: "Page not found.",
        statusCode: StatusCodes.Status404NotFound);
}
