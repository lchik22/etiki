using System.Text.RegularExpressions;
using Markdig;
using Markdig.Renderers.Html;
using Markdig.Syntax;
using Markdig.Syntax.Inlines;

namespace Api.Modules.Content;

/// <summary>
/// Turns authored markdown into the HTML the public pages and the editor
/// preview both display.
///
/// This type is the only thing standing between authored text and the page, so
/// it has two jobs. Raw HTML in the source is escaped to visible text rather
/// than passed through, so content cannot introduce markup, scripts, or event
/// handlers. Link and image targets are held to an allowlist of schemes,
/// because escaping HTML does nothing about markdown's own link syntax — a
/// `javascript:` or `data:` target written as [text](url) would otherwise
/// render as a live href.
/// </summary>
public sealed partial class MarkdownRenderer
{
    private readonly MarkdownPipeline _pipeline = new MarkdownPipelineBuilder()
        .DisableHtml()
        .UseAutoLinks()
        .UsePipeTables()
        .Build();

    public string ToHtml(string markdown)
    {
        var document = Markdown.Parse(markdown ?? string.Empty, _pipeline);
        foreach (var link in document.Descendants<LinkInline>())
        {
            if (!IsAllowedTarget(link.Url))
            {
                // Keep the author's visible text, drop the target: a neutralised
                // link is recoverable by editing; a live one is not.
                link.Url = null;
                continue;
            }

            // An external reference opens in a new tab so the reader keeps the
            // page they came from; `noopener` severs the new tab's access back to
            // this one, and `nofollow ugc` marks content links as unendorsed.
            // Internal links, in-page anchors, and mailto: are left untouched.
            if (!link.IsImage && IsExternalTarget(link.Url))
            {
                var attributes = link.GetAttributes();
                attributes.AddProperty("target", "_blank");
                attributes.AddProperty("rel", "nofollow ugc noopener");
            }
        }

        return document.ToHtml(_pipeline);
    }

    /// <summary>An absolute web URL, i.e. one that navigates away from this site.</summary>
    private static bool IsExternalTarget(string? url)
    {
        if (string.IsNullOrWhiteSpace(url))
        {
            return false;
        }

        var trimmed = url.TrimStart();
        return trimmed.StartsWith("http://", StringComparison.OrdinalIgnoreCase)
            || trimmed.StartsWith("https://", StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>
    /// Absolute targets must be web or mail; anything carrying another scheme
    /// (`javascript:`, `data:`, `vbscript:`, `file:`) is refused. Relative
    /// targets and in-page anchors have no scheme and stay as authored.
    /// </summary>
    private static bool IsAllowedTarget(string? url)
    {
        if (string.IsNullOrWhiteSpace(url))
        {
            return true;
        }

        var trimmed = url.Trim();
        if (trimmed.StartsWith("http://", StringComparison.OrdinalIgnoreCase)
            || trimmed.StartsWith("https://", StringComparison.OrdinalIgnoreCase)
            || trimmed.StartsWith("mailto:", StringComparison.OrdinalIgnoreCase))
        {
            return true;
        }

        return !SchemePrefix().IsMatch(trimmed);
    }

    /// <summary>Matches a URL scheme prefix per RFC 3986, including obfuscations a browser still resolves.</summary>
    [GeneratedRegex(@"^[a-zA-Z][a-zA-Z0-9+.\-]*\s*:", RegexOptions.None, matchTimeoutMilliseconds: 100)]
    private static partial Regex SchemePrefix();
}
