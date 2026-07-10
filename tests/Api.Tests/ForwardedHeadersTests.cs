using System.Net;
using FluentAssertions;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;

namespace Api.Tests;

/// <summary>
/// The API sits behind a reverse proxy that forwards the real client address in
/// CF-Connecting-IP. These tests prove the header is honored only when the
/// direct peer is inside the configured trusted network — a spoofed header from
/// any other source must not change the resolved client IP.
/// </summary>
public sealed class ForwardedHeadersTests
{
    private const string RealClientIp = "203.0.113.7";

    [Fact]
    public async Task ClientIp_ShouldComeFromHeader_WhenPeerIsTrusted()
    {
        var capture = new ClientIpCapture();
        using var factory = CreateFactory(capture, peerIp: "10.1.2.3", trustedNetworks: "10.0.0.0/8");
        using var client = factory.CreateClient();
        client.DefaultRequestHeaders.Add("CF-Connecting-IP", RealClientIp);

        await client.GetAsync("/health/live");

        capture.Resolved.Should().Be(IPAddress.Parse(RealClientIp));
    }

    [Fact]
    public async Task ClientIp_ShouldIgnoreHeader_WhenPeerIsUntrusted()
    {
        var capture = new ClientIpCapture();
        using var factory = CreateFactory(capture, peerIp: "192.0.2.9", trustedNetworks: "10.0.0.0/8");
        using var client = factory.CreateClient();
        client.DefaultRequestHeaders.Add("CF-Connecting-IP", RealClientIp);

        await client.GetAsync("/health/live");

        capture.Resolved.Should().Be(IPAddress.Parse("192.0.2.9"));
    }

    [Fact]
    public async Task ClientIp_ShouldIgnoreHeader_WhenNoTrustedNetworkConfigured()
    {
        var capture = new ClientIpCapture();
        using var factory = CreateFactory(capture, peerIp: "10.1.2.3", trustedNetworks: null);
        using var client = factory.CreateClient();
        client.DefaultRequestHeaders.Add("CF-Connecting-IP", RealClientIp);

        await client.GetAsync("/health/live");

        capture.Resolved.Should().Be(IPAddress.Parse("10.1.2.3"));
    }

    private static WebApplicationFactoryFixture CreateFactory(
        ClientIpCapture capture, string peerIp, string? trustedNetworks)
    {
        var factory = new WebApplicationFactoryFixture(builder =>
        {
            if (trustedNetworks is not null)
            {
                builder.UseSetting("ForwardedHeaders:TrustedNetworks", trustedNetworks);
            }

            builder.ConfigureServices(services =>
                services.AddSingleton<IStartupFilter>(
                    new RemoteIpStartupFilter(IPAddress.Parse(peerIp), capture)));
        });
        return factory;
    }

    private sealed class WebApplicationFactoryFixture(Action<IWebHostBuilder> configure) : ApiFactory
    {
        protected override void ConfigureWebHost(IWebHostBuilder builder)
        {
            base.ConfigureWebHost(builder);
            configure(builder);
        }
    }

    private sealed class ClientIpCapture
    {
        public IPAddress? Resolved { get; set; }
    }

    /// <summary>
    /// The in-memory test server has no real TCP connection, so this filter
    /// stamps a chosen peer address before the pipeline runs and captures the
    /// address the pipeline resolved after it completes.
    /// </summary>
    private sealed class RemoteIpStartupFilter(IPAddress peerIp, ClientIpCapture capture) : IStartupFilter
    {
        public Action<IApplicationBuilder> Configure(Action<IApplicationBuilder> next) =>
            app =>
            {
                app.Use(async (context, nextMiddleware) =>
                {
                    context.Connection.RemoteIpAddress = peerIp;
                    await nextMiddleware();
                    capture.Resolved = context.Connection.RemoteIpAddress;
                });
                next(app);
            };
    }
}
