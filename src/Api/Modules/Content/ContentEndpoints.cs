using System.Text;
using System.Xml.Linq;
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
        app.MapGet("/api/v1/sitemap.xml", GetSitemap);

        return app;
    }

    /// <summary>
    /// The fixed marketing pages the public site always serves, as
    /// locale-relative paths. Transactional flows (booking, manage links) are
    /// deliberately absent: they are reachable, but not landing pages.
    /// </summary>
    private static readonly string[] StaticPaths =
        ["", "routes", "drivers", "guides", "about", "custom-trip", "drive-with-us"];

    /// <summary>
    /// Sitemap generated from the database: the static pages plus exactly the
    /// published routes, guides, and editorial pages. Draft content is absent
    /// by the same predicate that hides it from the public endpoints.
    /// </summary>
    private static async Task<IResult> GetSitemap(
        IConfiguration config,
        AppDbContext db,
        CancellationToken cancellationToken)
    {
        var baseUrl = (config["App:PublicBaseUrl"] ?? "http://localhost:4200").TrimEnd('/');
        var prefix = $"{baseUrl}/{DefaultLocale}";

        var entries = StaticPaths
            .Select(path => (Loc: path.Length == 0 ? prefix : $"{prefix}/{path}", LastMod: (DateTime?)null))
            .ToList();

        var routes = await db.RouteProducts
            .AsNoTracking()
            .Where(route => route.Published)
            .OrderBy(route => route.Slug)
            .Select(route => new { route.Slug, route.UpdatedAtUtc })
            .ToListAsync(cancellationToken);
        entries.AddRange(routes.Select(route =>
            ($"{prefix}/routes/{route.Slug}", (DateTime?)route.UpdatedAtUtc)));

        var pages = await db.ContentPages
            .AsNoTracking()
            .Where(page => page.Locale == DefaultLocale && page.Status == ContentPageStatus.Published)
            .OrderBy(page => page.Slug)
            .Select(page => new { page.Slug, page.Kind, page.UpdatedAtUtc })
            .ToListAsync(cancellationToken);
        entries.AddRange(pages.Select(page => (
            page.Kind == ContentPageKind.Guide
                ? $"{prefix}/guides/{page.Slug}"
                : $"{prefix}/{page.Slug}",
            (DateTime?)page.UpdatedAtUtc)));

        XNamespace ns = "http://www.sitemaps.org/schemas/sitemap/0.9";
        var urlset = new XElement(
            ns + "urlset",
            entries.Select(entry => new XElement(
                ns + "url",
                new XElement(ns + "loc", entry.Loc),
                entry.LastMod is { } lastMod
                    ? new XElement(ns + "lastmod", lastMod.ToString("yyyy-MM-dd"))
                    : null)));

        var xml = $"""
            <?xml version="1.0" encoding="UTF-8"?>
            {urlset}
            """;
        return Results.Text(xml, "application/xml", Encoding.UTF8);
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
