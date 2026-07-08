using Api.Infrastructure;
using FluentAssertions;

namespace Api.Tests;

public class CorrelationIdTests(ApiFactory factory) : IClassFixture<ApiFactory>
{
    [Fact]
    public async Task Request_ShouldEchoCorrelationId_WhenClientProvidesOne()
    {
        var client = factory.CreateClient();
        var request = new HttpRequestMessage(HttpMethod.Get, "/health/live");
        request.Headers.Add(CorrelationIdMiddleware.HeaderName, "client-supplied-id-123");

        var response = await client.SendAsync(request);

        response.Headers.GetValues(CorrelationIdMiddleware.HeaderName)
            .Should().ContainSingle().Which.Should().Be("client-supplied-id-123");
    }

    [Fact]
    public async Task Request_ShouldGenerateCorrelationId_WhenHeaderIsMissing()
    {
        var client = factory.CreateClient();

        var response = await client.GetAsync("/health/live");

        response.Headers.GetValues(CorrelationIdMiddleware.HeaderName)
            .Should().ContainSingle().Which.Should().MatchRegex("^[0-9a-f]{32}$");
    }

    [Fact]
    public async Task Request_ShouldGenerateCorrelationId_WhenHeaderIsOversized()
    {
        var client = factory.CreateClient();
        var oversized = new string('x', 65);
        var request = new HttpRequestMessage(HttpMethod.Get, "/health/live");
        request.Headers.Add(CorrelationIdMiddleware.HeaderName, oversized);

        var response = await client.SendAsync(request);

        response.Headers.GetValues(CorrelationIdMiddleware.HeaderName)
            .Should().ContainSingle().Which.Should().NotBe(oversized);
    }
}
