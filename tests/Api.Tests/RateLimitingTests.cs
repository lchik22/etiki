using System.Net;
using System.Net.Http.Json;
using FluentAssertions;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.DependencyInjection;

namespace Api.Tests;

public sealed class RateLimitingTests : IAsyncLifetime
{
    private readonly RateLimitedApiFactory _factory = new();

    public Task InitializeAsync() => ((IAsyncLifetime)_factory).InitializeAsync();

    public Task DisposeAsync() => ((IAsyncLifetime)_factory).DisposeAsync();

    [Fact]
    public async Task AuthenticationLimit_ShouldPartitionByResolvedClientIp()
    {
        using var client = CreateClient();

        var first = await SendLoginAsync(client, peerIp: "10.1.2.3", clientIp: "203.0.113.10");
        var limited = await SendLoginAsync(client, peerIp: "10.1.2.3", clientIp: "203.0.113.10");
        var distinctClient = await SendLoginAsync(
            client, peerIp: "10.1.2.3", clientIp: "203.0.113.11");

        first.StatusCode.Should().Be(HttpStatusCode.Unauthorized);
        limited.StatusCode.Should().Be(HttpStatusCode.TooManyRequests);
        limited.Content.Headers.ContentType!.MediaType.Should().Be("application/problem+json");
        limited.Headers.RetryAfter.Should().NotBeNull();
        distinctClient.StatusCode.Should().Be(HttpStatusCode.Unauthorized);
    }

    [Fact]
    public async Task AuthenticationLimit_ShouldIgnoreSpoofedForwardingHeader_FromUntrustedPeer()
    {
        using var client = CreateClient();

        var first = await SendLoginAsync(client, peerIp: "192.0.2.9", clientIp: "203.0.113.20");
        var spoofedPartition = await SendLoginAsync(
            client, peerIp: "192.0.2.9", clientIp: "203.0.113.21");

        first.StatusCode.Should().Be(HttpStatusCode.Unauthorized);
        spoofedPartition.StatusCode.Should().Be(HttpStatusCode.TooManyRequests);
    }

    private HttpClient CreateClient() => _factory.CreateClient(
        new WebApplicationFactoryClientOptions
        {
            BaseAddress = new Uri("https://localhost"),
            HandleCookies = false,
        });

    private static Task<HttpResponseMessage> SendLoginAsync(
        HttpClient client,
        string peerIp,
        string clientIp)
    {
        var request = new HttpRequestMessage(HttpMethod.Post, "/api/v1/auth/login")
        {
            Content = JsonContent.Create(new
            {
                email = "rate-limit@example.test",
                password = "Wrong#Pass1",
                turnstileToken = "verified-token",
            }),
        };
        request.Headers.Add("X-Test-Peer-IP", peerIp);
        request.Headers.Add("CF-Connecting-IP", clientIp);
        return client.SendAsync(request);
    }

    private sealed class RateLimitedApiFactory : PostgresApiFactory
    {
        protected override void ConfigureWebHost(IWebHostBuilder builder)
        {
            base.ConfigureWebHost(builder);
            builder.UseSetting("ForwardedHeaders:TrustedNetworks", "10.0.0.0/8");
            builder.UseSetting("RateLimiting:AuthenticationPermitLimit", "1");
            builder.ConfigureServices(services =>
                services.AddSingleton<IStartupFilter>(new PeerAddressStartupFilter()));
        }
    }

    private sealed class PeerAddressStartupFilter : IStartupFilter
    {
        public Action<IApplicationBuilder> Configure(Action<IApplicationBuilder> next) => app =>
        {
            app.Use(async (context, nextMiddleware) =>
            {
                if (context.Request.Headers.TryGetValue("X-Test-Peer-IP", out var values)
                    && IPAddress.TryParse(values.ToString(), out var peerIp))
                {
                    context.Connection.RemoteIpAddress = peerIp;
                }

                await nextMiddleware();
            });
            next(app);
        };
    }
}
