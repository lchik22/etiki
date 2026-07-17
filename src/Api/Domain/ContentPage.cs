namespace Api.Domain;

/// <summary>
/// What a content row is, which decides where it is published and how it is
/// marked up. Guides are listed together and carry article metadata; pages are
/// standalone and reached only by their own URL.
/// </summary>
public enum ContentPageKind
{
    /// <summary>A standalone page: legal text, the insurance rules, about.</summary>
    Page = 1,

    /// <summary>A practical guide, listed on the guides index.</summary>
    Guide = 2,
}

public enum ContentPageStatus
{
    Draft = 1,
    Published = 2,
}

/// <summary>
/// Editorial content authored in markdown and rendered to HTML at read time.
/// One row is one page in one language: the same slug is republished per locale
/// rather than carrying translations inline.
/// </summary>
public class ContentPage
{
    public long Id { get; set; }

    public string Slug { get; set; } = null!;

    /// <summary>Language of this row's body, matching the site's URL locale prefix.</summary>
    public string Locale { get; set; } = null!;

    public ContentPageKind Kind { get; set; } = ContentPageKind.Page;

    public string Title { get; set; } = null!;

    public string BodyMarkdown { get; set; } = null!;

    public ContentPageStatus Status { get; set; } = ContentPageStatus.Draft;

    /// <summary>Overrides <see cref="Title"/> in the document title when set.</summary>
    public string? SeoTitle { get; set; }

    public string? SeoDescription { get; set; }

    /// <summary>First publication instant; unset while the page has never been published.</summary>
    public DateTime? PublishedAtUtc { get; set; }

    public DateTime CreatedAtUtc { get; set; } = DateTime.UtcNow;

    public DateTime UpdatedAtUtc { get; set; } = DateTime.UtcNow;
}
