using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using Api.Domain;
using Api.Infrastructure;
using FluentAssertions;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace Api.Tests;

/// <summary>
/// The content CMS end to end: what an author can do, and what the public can
/// see of it.
/// </summary>
[Collection(PostgresCollection.Name)]
public class ContentPageEndpointsTests(PostgresApiFactory factory)
{
    private record AuthResult(string AccessToken);

    private record AdminPageDto(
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

    private record PageDto(
        string Slug,
        string Locale,
        string Kind,
        string Title,
        string BodyHtml,
        string? SeoTitle,
        string? SeoDescription,
        DateTime? PublishedAtUtc);

    private record GuideDto(string Slug, string Title, string? SeoDescription, DateTime? PublishedAtUtc);

    private record RenderedDto(string BodyHtml);

    [Fact]
    public async Task AdminContent_ShouldReject_Anonymous()
    {
        using var client = CreateClient();

        var response = await client.GetAsync("/api/v1/admin/content/pages");

        response.StatusCode.Should().Be(HttpStatusCode.Unauthorized);
    }

    [Fact]
    public async Task CreatedPage_ShouldStartAsDraft_AndStayInvisibleToThePublic()
    {
        var slug = UniqueSlug();
        using var admin = await CreateAdminClientAsync();

        var created = await CreatePageAsync(admin, slug, "page");

        created.Status.Should().Be("draft");
        created.PublishedAtUtc.Should().BeNull();

        using var client = CreateClient();
        var publicResponse = await client.GetAsync($"/api/v1/content/{slug}");

        // A draft is indistinguishable from a page that does not exist, so an
        // unpublished slug cannot be found by guessing it.
        publicResponse.StatusCode.Should().Be(HttpStatusCode.NotFound);
    }

    [Fact]
    public async Task PublishedPage_ShouldBePublic_AsRenderedHtml()
    {
        var slug = UniqueSlug();
        using var admin = await CreateAdminClientAsync();
        var created = await CreatePageAsync(
            admin,
            slug,
            "page",
            body: "## Coverage\n\nA policy of **30 000 GEL** is required.");

        var published = await PublishAsync(admin, created.Id);
        published.Status.Should().Be("published");
        published.PublishedAtUtc.Should().NotBeNull();

        using var client = CreateClient();
        var page = await client.GetFromJsonAsync<PageDto>($"/api/v1/content/{slug}");

        page!.Slug.Should().Be(slug);
        page.Kind.Should().Be("page");
        page.BodyHtml.Should().Contain("<h2").And.Contain("<strong>30 000 GEL</strong>");
        // The API serves rendered HTML; markdown never reaches the browser.
        page.BodyHtml.Should().NotContain("##");
    }

    [Fact]
    public async Task Unpublishing_ShouldWithdrawThePage_AndKeepItsFirstPublicationInstant()
    {
        var slug = UniqueSlug();
        using var admin = await CreateAdminClientAsync();
        var created = await CreatePageAsync(admin, slug, "page");
        var published = await PublishAsync(admin, created.Id);

        var unpublished = await PostAsync<AdminPageDto>(
            admin, $"/api/v1/admin/content/pages/{created.Id}/unpublish");

        unpublished.Status.Should().Be("draft");
        // The publish response carries the in-memory instant at tick precision;
        // the database stores microseconds, so a round-tripped read matches
        // only up to that precision.
        unpublished.PublishedAtUtc.Should().BeCloseTo(
            published.PublishedAtUtc!.Value, TimeSpan.FromMicroseconds(1));

        using var client = CreateClient();
        (await client.GetAsync($"/api/v1/content/{slug}")).StatusCode
            .Should().Be(HttpStatusCode.NotFound);
    }

    [Fact]
    public async Task Republishing_ShouldKeepTheOriginalPublicationInstant()
    {
        var slug = UniqueSlug();
        using var admin = await CreateAdminClientAsync();
        var created = await CreatePageAsync(admin, slug, "guide");
        var firstPublish = await PublishAsync(admin, created.Id);

        await PostAsync<AdminPageDto>(admin, $"/api/v1/admin/content/pages/{created.Id}/unpublish");
        var republished = await PublishAsync(admin, created.Id);

        // The publication instant dates the article and orders the guide list;
        // a correction is not a new publication. Compared at the database's
        // microsecond precision — the first response still carries ticks.
        republished.PublishedAtUtc.Should().BeCloseTo(
            firstPublish.PublishedAtUtc!.Value, TimeSpan.FromMicroseconds(1));
    }

    [Fact]
    public async Task EditingAPublishedPage_ShouldChangeWhatThePublicReads()
    {
        var slug = UniqueSlug();
        using var admin = await CreateAdminClientAsync();
        var created = await CreatePageAsync(admin, slug, "page", body: "Coverage is **20 000 GEL**.");
        await PublishAsync(admin, created.Id);

        var update = await admin.PutAsJsonAsync(
            $"/api/v1/admin/content/pages/{created.Id}",
            new
            {
                slug,
                locale = "en",
                kind = "page",
                title = "Insurance rules",
                bodyMarkdown = "Coverage is **30 000 GEL**.",
                seoTitle = (string?)null,
                seoDescription = (string?)null,
            });
        update.StatusCode.Should().Be(HttpStatusCode.OK);

        using var client = CreateClient();
        var page = await client.GetFromJsonAsync<PageDto>($"/api/v1/content/{slug}");

        // Correcting live legal text is an edit, not a redeploy.
        page!.BodyHtml.Should().Contain("30 000 GEL").And.NotContain("20 000 GEL");
    }

    [Fact]
    public async Task GuideList_ShouldCarryPublishedGuidesOnly_NewestFirst()
    {
        using var admin = await CreateAdminClientAsync();
        await ClearContentAsync();

        var older = await CreatePageAsync(admin, UniqueSlug(), "guide", title: "Older guide");
        var newer = await CreatePageAsync(admin, UniqueSlug(), "guide", title: "Newer guide");
        var draftGuide = await CreatePageAsync(admin, UniqueSlug(), "guide", title: "Draft guide");
        var staticPage = await CreatePageAsync(admin, UniqueSlug(), "page", title: "Legal page");

        await PublishAsync(admin, older.Id);
        await PublishAsync(admin, newer.Id);
        await PublishAsync(admin, staticPage.Id);

        using var client = CreateClient();
        var guides = (await client.GetFromJsonAsync<List<GuideDto>>("/api/v1/guides"))!;

        var titles = guides.Select(guide => guide.Title).ToList();
        titles.Should().NotContain("Draft guide", "drafts are not published");
        titles.Should().NotContain("Legal page", "a static page is not a guide");
        titles.Should().Contain("Older guide").And.Contain("Newer guide");
        titles.IndexOf("Newer guide").Should().BeLessThan(titles.IndexOf("Older guide"));
    }

    [Fact]
    public async Task Slug_ShouldBeUniquePerLocale()
    {
        var slug = UniqueSlug();
        using var admin = await CreateAdminClientAsync();
        await CreatePageAsync(admin, slug, "page");

        var duplicate = await admin.PostAsJsonAsync("/api/v1/admin/content/pages", new
        {
            slug,
            locale = "en",
            kind = "page",
            title = "Another page on the same slug",
            bodyMarkdown = "Body.",
            seoTitle = (string?)null,
            seoDescription = (string?)null,
        });

        duplicate.StatusCode.Should().Be(HttpStatusCode.Conflict);
    }

    [Fact]
    public async Task Preview_ShouldRenderUnsavedMarkdown_ThroughThePublicRenderer()
    {
        using var admin = await CreateAdminClientAsync();

        var response = await admin.PostAsJsonAsync(
            "/api/v1/admin/content/preview",
            new { bodyMarkdown = "**bold** and <script>alert('x')</script>" });

        response.StatusCode.Should().Be(HttpStatusCode.OK);
        var rendered = (await response.Content.ReadFromJsonAsync<RenderedDto>())!;
        rendered.BodyHtml.Should().Contain("<strong>bold</strong>");
        // The preview must not flatter the draft: it sanitizes exactly as the page does.
        rendered.BodyHtml.Should().NotContain("<script");
    }

    [Fact]
    public async Task AuthoredScriptAndLinkPayloads_ShouldNeverReachThePublicPageAsMarkup()
    {
        var slug = UniqueSlug();
        using var admin = await CreateAdminClientAsync();
        var created = await CreatePageAsync(
            admin,
            slug,
            "page",
            body: "<script>alert('x')</script>\n\n[click](javascript:alert('x'))");
        await PublishAsync(admin, created.Id);

        using var client = CreateClient();
        var page = await client.GetFromJsonAsync<PageDto>($"/api/v1/content/{slug}");

        page!.BodyHtml.Should().NotContain("<script");
        page.BodyHtml.Should().NotContain("javascript:");
    }

    [Fact]
    public async Task UnsupportedLocale_ShouldNotResolve()
    {
        var slug = UniqueSlug();
        using var admin = await CreateAdminClientAsync();
        var created = await CreatePageAsync(admin, slug, "page");
        await PublishAsync(admin, created.Id);

        using var client = CreateClient();

        (await client.GetAsync($"/api/v1/content/{slug}?locale=ru")).StatusCode
            .Should().Be(HttpStatusCode.NotFound);
    }

    [Theory]
    [InlineData("Not A Slug")]
    [InlineData("Trailing-")]
    [InlineData("UPPER")]
    public async Task InvalidSlug_ShouldBeRejected(string slug)
    {
        using var admin = await CreateAdminClientAsync();

        var response = await admin.PostAsJsonAsync("/api/v1/admin/content/pages", new
        {
            slug,
            locale = "en",
            kind = "page",
            title = "Title",
            bodyMarkdown = "Body.",
            seoTitle = (string?)null,
            seoDescription = (string?)null,
        });

        response.StatusCode.Should().Be(HttpStatusCode.BadRequest);
    }

    private static string UniqueSlug() => $"page-{Guid.NewGuid():n}";

    private async Task<AdminPageDto> CreatePageAsync(
        HttpClient admin,
        string slug,
        string kind,
        string title = "A content page",
        string body = "Body text.")
    {
        var response = await admin.PostAsJsonAsync("/api/v1/admin/content/pages", new
        {
            slug,
            locale = "en",
            kind,
            title,
            bodyMarkdown = body,
            seoTitle = (string?)null,
            seoDescription = "How this page reads in search results.",
        });
        response.StatusCode.Should().Be(HttpStatusCode.Created);
        return (await response.Content.ReadFromJsonAsync<AdminPageDto>())!;
    }

    private Task<AdminPageDto> PublishAsync(HttpClient admin, long id) =>
        PostAsync<AdminPageDto>(admin, $"/api/v1/admin/content/pages/{id}/publish");

    private static async Task<T> PostAsync<T>(HttpClient client, string path)
    {
        var response = await client.PostAsync(path, null);
        response.StatusCode.Should().Be(HttpStatusCode.OK);
        return (await response.Content.ReadFromJsonAsync<T>())!;
    }

    private async Task ClearContentAsync()
    {
        await using var scope = factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        await db.ContentPages.ExecuteDeleteAsync();
    }

    private HttpClient CreateClient() => factory.CreateClient(new WebApplicationFactoryClientOptions
    {
        BaseAddress = new Uri("https://localhost"),
        HandleCookies = false,
    });

    private async Task<HttpClient> CreateAdminClientAsync()
    {
        var client = CreateClient();
        var login = await client.PostAsJsonAsync("/api/v1/auth/login", new
        {
            email = PostgresApiFactory.AdminEmail,
            password = PostgresApiFactory.AdminPassword,
            turnstileToken = "verified-token",
        });
        login.StatusCode.Should().Be(HttpStatusCode.OK);
        var auth = (await login.Content.ReadFromJsonAsync<AuthResult>())!;
        client.DefaultRequestHeaders.Authorization =
            new AuthenticationHeaderValue("Bearer", auth.AccessToken);
        return client;
    }
}
