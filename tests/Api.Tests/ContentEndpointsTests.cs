using System.Net;
using FluentAssertions;

namespace Api.Tests;

public class ContentEndpointsTests(ApiFactory factory) : IClassFixture<ApiFactory>
{
    [Fact]
    public async Task Sitemap_ShouldReturnUrlsetXml_WhenRequested()
    {
        var client = factory.CreateClient();

        var response = await client.GetAsync("/api/v1/sitemap.xml");

        response.StatusCode.Should().Be(HttpStatusCode.OK);
        response.Content.Headers.ContentType!.MediaType.Should().Be("application/xml");
        var body = await response.Content.ReadAsStringAsync();
        body.Should().Contain("<urlset").And.Contain("/en");
    }
}
