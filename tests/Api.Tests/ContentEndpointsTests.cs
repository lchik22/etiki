using System.Net;
using System.Xml.Linq;
using Api.Domain;
using Api.Infrastructure;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace Api.Tests;

/// <summary>
/// The sitemap is a promise about what the public site serves: every published
/// route, guide, and editorial page — and nothing that is unpublished.
/// </summary>
[Collection(PostgresCollection.Name)]
public class ContentEndpointsTests(PostgresApiFactory factory)
{
    private const string PublishedRouteSlug = "sitemap-published-route";
    private const string UnpublishedRouteSlug = "sitemap-unpublished-route";
    private const string PublishedGuideSlug = "sitemap-published-guide";
    private const string DraftGuideSlug = "sitemap-draft-guide";
    private const string PublishedPageSlug = "sitemap-published-page";
    private const string OtherLocalePageSlug = "sitemap-other-locale-page";

    [Fact]
    public async Task Sitemap_ShouldListPublishedContent_AndExcludeEverythingElse()
    {
        await SeedAsync();
        using var client = factory.CreateClient();

        var response = await client.GetAsync("/api/v1/sitemap.xml");

        response.StatusCode.Should().Be(HttpStatusCode.OK);
        response.Content.Headers.ContentType!.MediaType.Should().Be("application/xml");

        var body = await response.Content.ReadAsStringAsync();
        var document = XDocument.Parse(body);
        XNamespace ns = "http://www.sitemaps.org/schemas/sitemap/0.9";
        document.Root!.Name.Should().Be(ns + "urlset");

        var locs = document.Root.Elements(ns + "url")
            .Select(url => url.Element(ns + "loc")!.Value)
            .ToList();
        const string prefix = "http://localhost:4200/en";

        locs.Should().OnlyHaveUniqueItems();
        locs.Should().Contain(
        [
            prefix,
            $"{prefix}/routes",
            $"{prefix}/drivers",
            $"{prefix}/guides",
            $"{prefix}/about",
            $"{prefix}/custom-trip",
            $"{prefix}/drive-with-us",
            $"{prefix}/routes/{PublishedRouteSlug}",
            $"{prefix}/guides/{PublishedGuideSlug}",
            $"{prefix}/{PublishedPageSlug}",
        ]);

        // Unpublished content must be undiscoverable here, and a published row
        // in a locale the site does not serve has no URL to list.
        locs.Should().NotContain(loc =>
            loc.Contains(UnpublishedRouteSlug)
            || loc.Contains(DraftGuideSlug)
            || loc.Contains(OtherLocalePageSlug));

        // Guides live under /guides, never at the bare editorial-page path.
        locs.Should().NotContain($"{prefix}/{PublishedGuideSlug}");

        var databaseEntries = document.Root.Elements(ns + "url")
            .Where(url => url.Element(ns + "loc")!.Value.Contains("sitemap-"))
            .ToList();
        databaseEntries.Should().NotBeEmpty();
        databaseEntries.Should().OnlyContain(url => url.Element(ns + "lastmod") != null);
    }

    /// <summary>
    /// Seeds one graph shared by the tests in this class. The factory (and
    /// database) is shared across the collection, so seeding is skipped once present.
    /// </summary>
    private async Task SeedAsync()
    {
        using var scope = factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        if (await db.RouteProducts.AnyAsync(r => r.Slug == PublishedRouteSlug))
        {
            return;
        }

        var departure = new Place
        {
            Slug = "sitemap-departure",
            NameEn = "Sitemap Departure",
            Region = "Test Region",
        };
        db.RouteProducts.AddRange(
            new RouteProduct
            {
                Slug = PublishedRouteSlug,
                TitleEn = "Sitemap Published Route",
                SummaryEn = "Listed.",
                Type = RouteType.DayTrip,
                DurationHours = 8,
                DeparturePlace = departure,
                Published = true,
            },
            new RouteProduct
            {
                Slug = UnpublishedRouteSlug,
                TitleEn = "Sitemap Unpublished Route",
                SummaryEn = "Not listed.",
                Type = RouteType.Transfer,
                DurationHours = 1,
                DeparturePlace = departure,
                Published = false,
            });

        db.ContentPages.AddRange(
            new ContentPage
            {
                Slug = PublishedGuideSlug,
                Locale = "en",
                Kind = ContentPageKind.Guide,
                Title = "Sitemap Published Guide",
                BodyMarkdown = "Listed.",
                Status = ContentPageStatus.Published,
                PublishedAtUtc = DateTime.UtcNow,
            },
            new ContentPage
            {
                Slug = DraftGuideSlug,
                Locale = "en",
                Kind = ContentPageKind.Guide,
                Title = "Sitemap Draft Guide",
                BodyMarkdown = "Not listed.",
                Status = ContentPageStatus.Draft,
            },
            new ContentPage
            {
                Slug = PublishedPageSlug,
                Locale = "en",
                Kind = ContentPageKind.Page,
                Title = "Sitemap Published Page",
                BodyMarkdown = "Listed.",
                Status = ContentPageStatus.Published,
                PublishedAtUtc = DateTime.UtcNow,
            },
            new ContentPage
            {
                Slug = OtherLocalePageSlug,
                Locale = "ru",
                Kind = ContentPageKind.Page,
                Title = "Sitemap Other Locale Page",
                BodyMarkdown = "Not listed.",
                Status = ContentPageStatus.Published,
                PublishedAtUtc = DateTime.UtcNow,
            });

        await db.SaveChangesAsync();
    }
}
