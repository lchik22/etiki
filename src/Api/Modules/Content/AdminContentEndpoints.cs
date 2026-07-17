using Api.Domain;
using Api.Infrastructure;
using Api.Modules.Identity;
using Microsoft.EntityFrameworkCore;

namespace Api.Modules.Content;

public static class AdminContentEndpoints
{
    public static IEndpointRouteBuilder MapAdminContentEndpoints(this IEndpointRouteBuilder app)
    {
        var group = app.MapGroup("/api/v1/admin/content").RequireAuthorization(AuthPolicies.Admin);

        group.MapGet("/pages", ListPages);
        group.MapGet("/pages/{id:long}", GetPage);
        group.MapPost("/pages", CreatePage).WithValidation<SaveContentPageRequest>();
        group.MapPut("/pages/{id:long}", UpdatePage).WithValidation<SaveContentPageRequest>();
        group.MapPost("/pages/{id:long}/publish", PublishPage);
        group.MapPost("/pages/{id:long}/unpublish", UnpublishPage);
        group.MapDelete("/pages/{id:long}", DeletePage);
        group.MapPost("/preview", Preview).WithValidation<RenderMarkdownRequest>();

        return app;
    }

    private static async Task<IResult> ListPages(
        AppDbContext db,
        CancellationToken cancellationToken)
    {
        var pages = await db.ContentPages
            .AsNoTracking()
            .OrderBy(row => row.Kind)
            .ThenBy(row => row.Slug)
            .ThenBy(row => row.Locale)
            .Select(row => new AdminContentPageSummaryResponse(
                row.Id,
                row.Slug,
                row.Locale,
                ContentValues.KindValue(row.Kind),
                row.Title,
                ContentValues.StatusValue(row.Status),
                row.PublishedAtUtc,
                row.UpdatedAtUtc))
            .ToListAsync(cancellationToken);

        return TypedResults.Ok(pages);
    }

    private static async Task<IResult> GetPage(
        long id,
        AppDbContext db,
        CancellationToken cancellationToken)
    {
        var page = await db.ContentPages
            .AsNoTracking()
            .SingleOrDefaultAsync(row => row.Id == id, cancellationToken);
        return page is null ? PageNotFound() : TypedResults.Ok(Map(page));
    }

    private static async Task<IResult> CreatePage(
        SaveContentPageRequest request,
        AppDbContext db,
        CancellationToken cancellationToken)
    {
        ContentValues.TryParseKind(request.Kind, out var kind);
        var page = new ContentPage
        {
            Slug = request.Slug,
            Locale = request.Locale,
            Kind = kind,
            Title = request.Title,
            BodyMarkdown = request.BodyMarkdown,
            SeoTitle = NullIfBlank(request.SeoTitle),
            SeoDescription = NullIfBlank(request.SeoDescription),
            Status = ContentPageStatus.Draft,
        };
        db.ContentPages.Add(page);

        if (!await TrySaveAsync(db, cancellationToken))
        {
            return SlugTaken();
        }

        return TypedResults.Created($"/api/v1/admin/content/pages/{page.Id}", Map(page));
    }

    private static async Task<IResult> UpdatePage(
        long id,
        SaveContentPageRequest request,
        AppDbContext db,
        TimeProvider timeProvider,
        CancellationToken cancellationToken)
    {
        var page = await db.ContentPages.SingleOrDefaultAsync(row => row.Id == id, cancellationToken);
        if (page is null)
        {
            return PageNotFound();
        }

        ContentValues.TryParseKind(request.Kind, out var kind);
        page.Slug = request.Slug;
        page.Locale = request.Locale;
        page.Kind = kind;
        page.Title = request.Title;
        page.BodyMarkdown = request.BodyMarkdown;
        page.SeoTitle = NullIfBlank(request.SeoTitle);
        page.SeoDescription = NullIfBlank(request.SeoDescription);
        page.UpdatedAtUtc = timeProvider.GetUtcNow().UtcDateTime;

        return await TrySaveAsync(db, cancellationToken)
            ? TypedResults.Ok(Map(page))
            : SlugTaken();
    }

    /// <summary>
    /// Publishing an edited page is the same action as publishing it the first
    /// time, so a live page's corrections go out the way they were authored.
    /// The first publication instant is kept, because it is what orders the
    /// guide list and dates an article.
    /// </summary>
    private static Task<IResult> PublishPage(
        long id,
        AppDbContext db,
        TimeProvider timeProvider,
        CancellationToken cancellationToken) =>
        SetStatusAsync(id, ContentPageStatus.Published, db, timeProvider, cancellationToken);

    private static Task<IResult> UnpublishPage(
        long id,
        AppDbContext db,
        TimeProvider timeProvider,
        CancellationToken cancellationToken) =>
        SetStatusAsync(id, ContentPageStatus.Draft, db, timeProvider, cancellationToken);

    private static async Task<IResult> SetStatusAsync(
        long id,
        ContentPageStatus status,
        AppDbContext db,
        TimeProvider timeProvider,
        CancellationToken cancellationToken)
    {
        var page = await db.ContentPages.SingleOrDefaultAsync(row => row.Id == id, cancellationToken);
        if (page is null)
        {
            return PageNotFound();
        }

        var now = timeProvider.GetUtcNow().UtcDateTime;
        page.Status = status;
        page.UpdatedAtUtc = now;
        if (status == ContentPageStatus.Published)
        {
            page.PublishedAtUtc ??= now;
        }

        await db.SaveChangesAsync(cancellationToken);
        return TypedResults.Ok(Map(page));
    }

    private static async Task<IResult> DeletePage(
        long id,
        AppDbContext db,
        CancellationToken cancellationToken)
    {
        var page = await db.ContentPages.SingleOrDefaultAsync(row => row.Id == id, cancellationToken);
        if (page is null)
        {
            return PageNotFound();
        }

        db.ContentPages.Remove(page);
        await db.SaveChangesAsync(cancellationToken);
        return TypedResults.NoContent();
    }

    /// <summary>
    /// Renders unsaved markdown through the same path the public page uses, so
    /// the editor preview cannot flatter the draft.
    /// </summary>
    private static IResult Preview(RenderMarkdownRequest request, MarkdownRenderer markdown) =>
        TypedResults.Ok(new RenderedMarkdownResponse(markdown.ToHtml(request.BodyMarkdown)));

    private static async Task<bool> TrySaveAsync(AppDbContext db, CancellationToken cancellationToken)
    {
        try
        {
            await db.SaveChangesAsync(cancellationToken);
            return true;
        }
        catch (DbUpdateException ex) when (ex.IsUniqueViolation())
        {
            return false;
        }
    }

    private static AdminContentPageResponse Map(ContentPage page) => new(
        page.Id,
        page.Slug,
        page.Locale,
        ContentValues.KindValue(page.Kind),
        page.Title,
        page.BodyMarkdown,
        ContentValues.StatusValue(page.Status),
        page.SeoTitle,
        page.SeoDescription,
        page.PublishedAtUtc,
        page.UpdatedAtUtc);

    private static string? NullIfBlank(string? value) =>
        string.IsNullOrWhiteSpace(value) ? null : value;

    private static IResult PageNotFound() => TypedResults.Problem(
        title: "Content page not found.",
        statusCode: StatusCodes.Status404NotFound);

    private static IResult SlugTaken() => TypedResults.Problem(
        title: "That slug is already used in this language.",
        detail: "Choose another slug, or edit the existing page.",
        statusCode: StatusCodes.Status409Conflict);
}
