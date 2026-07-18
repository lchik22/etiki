using Api.Modules.Content;
using FluentAssertions;

namespace Api.Tests;

public class MarkdownRendererTests
{
    private readonly MarkdownRenderer _renderer = new();

    [Fact]
    public void ToHtml_ShouldRenderOrdinaryMarkdown()
    {
        var html = _renderer.ToHtml("## Coverage\n\nA policy of **30 000 GEL** is required.");

        html.Should().Contain("<h2");
        html.Should().Contain("Coverage");
        html.Should().Contain("<strong>30 000 GEL</strong>");
    }

    /// <summary>
    /// The renderer is the only sanitizer, so raw HTML must never survive as
    /// markup. The payload stays visible as the text the author typed, which is
    /// inert: the tag brackets are escaped, so nothing is an element and no
    /// attribute is ever parsed.
    /// </summary>
    [Theory]
    [InlineData("<script>alert('x')</script>")]
    [InlineData("<img src=x onerror=alert('x')>")]
    [InlineData("<iframe src=\"https://evil.test\"></iframe>")]
    [InlineData("<div onclick=\"steal()\">click</div>")]
    [InlineData("<a href=\"javascript:alert('x')\">link</a>")]
    public void ToHtml_ShouldEscapeRawHtml_RatherThanEmitIt(string markdown)
    {
        var html = _renderer.ToHtml(markdown);

        html.Should().NotContain("<script").And.NotContain("<iframe");
        html.Should().NotContain("<img").And.NotContain("<div").And.NotContain("<a href");
        html.Should().Contain("&lt;");
    }

    /// <summary>
    /// Escaping HTML says nothing about markdown's own link syntax, which is a
    /// separate route to a live href.
    /// </summary>
    [Theory]
    [InlineData("[click](javascript:alert('x'))")]
    [InlineData("[click](JavaScript:alert('x'))")]
    [InlineData("[click](java\tscript:alert('x'))")]
    [InlineData("[click](data:text/html;base64,PHNjcmlwdD5hbGVydCgxKTwvc2NyaXB0Pg==)")]
    [InlineData("[click](vbscript:msgbox)")]
    [InlineData("![shot](javascript:alert('x'))")]
    public void ToHtml_ShouldNeutraliseDisallowedLinkSchemes(string markdown)
    {
        var html = _renderer.ToHtml(markdown);

        html.Should().NotContain("javascript:");
        html.Should().NotContain("vbscript:");
        html.Should().NotContain("data:text/html");
    }

    [Theory]
    [InlineData("[rules](/en/insurance-2026)", "/en/insurance-2026")]
    [InlineData("[section](#coverage)", "#coverage")]
    [InlineData("[mail](mailto:hello@example.test)", "mailto:hello@example.test")]
    public void ToHtml_ShouldKeepAllowedTargets(string markdown, string expectedHref)
    {
        var html = _renderer.ToHtml(markdown);

        html.Should().Contain($"href=\"{expectedHref}\"");
    }

    [Fact]
    public void ToHtml_ShouldOpenExternalLinksInANewTab_AsUntrustedAndSevered()
    {
        var html = _renderer.ToHtml("[the checker](https://example.test/rules)");

        html.Should().Contain("href=\"https://example.test/rules\"");
        html.Should().Contain("target=\"_blank\"");
        html.Should().Contain("nofollow");
        html.Should().Contain("ugc");
        // noopener severs the new tab's window.opener access back to this page.
        html.Should().Contain("noopener");
    }

    /// <summary>
    /// Internal navigation, in-page anchors, and mail links stay in the same tab
    /// and carry no external-link attributes: a new tab is for leaving the site.
    /// </summary>
    [Theory]
    [InlineData("[rules](/en/insurance-2026)")]
    [InlineData("[section](#coverage)")]
    [InlineData("[mail](mailto:hello@example.test)")]
    public void ToHtml_ShouldKeepInternalAndMailLinksInTheSameTab(string markdown)
    {
        var html = _renderer.ToHtml(markdown);

        html.Should().NotContain("target=\"_blank\"");
        html.Should().NotContain("noopener");
    }

    [Fact]
    public void ToHtml_ShouldRenderTables_UsedByTheRulesContent()
    {
        var html = _renderer.ToHtml("""
            | Passport | Outcome |
            |---|---|
            | A | Visa-free |
            """);

        html.Should().Contain("<table>");
        html.Should().Contain("Visa-free");
    }

    [Fact]
    public void ToHtml_ShouldReturnEmpty_WhenBodyIsEmpty()
    {
        _renderer.ToHtml(string.Empty).Should().BeEmpty();
    }
}
