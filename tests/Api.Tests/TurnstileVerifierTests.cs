using System.Net;
using System.Text.Json;
using Api.Infrastructure.Turnstile;
using FluentAssertions;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;

namespace Api.Tests;

public class TurnstileVerifierTests
{
    [Fact]
    public async Task Verify_ShouldAcceptMatchingSuccess_AndSendServerContext()
    {
        string? requestJson = null;
        var verifier = CreateVerifier(async (request, cancellationToken) =>
        {
            requestJson = await request.Content!.ReadAsStringAsync(cancellationToken);
            return JsonResponse(HttpStatusCode.OK, """
                {"success":true,"action":"booking_submit","hostname":"staging.etiki.ge"}
                """);
        });

        var result = await verifier.VerifyAsync(
            "test-token",
            TurnstileActions.BookingSubmit,
            "203.0.113.10");

        result.Should().Be(TurnstileVerificationResult.Verified);
        using var body = JsonDocument.Parse(requestJson!);
        body.RootElement.GetProperty("secret").GetString().Should().Be("test-secret");
        body.RootElement.GetProperty("response").GetString().Should().Be("test-token");
        body.RootElement.GetProperty("remoteip").GetString().Should().Be("203.0.113.10");
    }

    [Theory]
    [InlineData(false, "booking_submit", "staging.etiki.ge")]
    [InlineData(true, "another_action", "staging.etiki.ge")]
    [InlineData(true, "booking_submit", "other.example.test")]
    public async Task Verify_ShouldRejectFailureOrMismatchedContext(
        bool success,
        string action,
        string hostname)
    {
        var verifier = CreateVerifier((_, _) => Task.FromResult(JsonResponse(
            HttpStatusCode.OK,
            $$"""{"success":{{success.ToString().ToLowerInvariant()}},"action":"{{action}}","hostname":"{{hostname}}"}""")));

        var result = await verifier.VerifyAsync(
            "test-token",
            TurnstileActions.BookingSubmit,
            "203.0.113.10");

        result.Should().Be(TurnstileVerificationResult.Rejected);
    }

    /// <summary>
    /// Each public form declares its own action, so a token minted on one form
    /// must not be spendable on another.
    /// </summary>
    [Fact]
    public async Task Verify_ShouldRejectTokenMintedForAnotherForm()
    {
        var verifier = CreateVerifier((_, _) => Task.FromResult(JsonResponse(
            HttpStatusCode.OK,
            """{"success":true,"action":"custom_trip_submit","hostname":"staging.etiki.ge"}""")));

        var result = await verifier.VerifyAsync(
            "test-token",
            TurnstileActions.BookingSubmit,
            "203.0.113.10");

        result.Should().Be(TurnstileVerificationResult.Rejected);
    }

    [Theory]
    [InlineData(TurnstileActions.BookingSubmit)]
    [InlineData(TurnstileActions.CustomTripSubmit)]
    [InlineData(TurnstileActions.DriverApplicationSubmit)]
    public async Task Verify_ShouldAcceptEachFormAction_WhenTheTokenMatches(string action)
    {
        var verifier = CreateVerifier((_, _) => Task.FromResult(JsonResponse(
            HttpStatusCode.OK,
            $$"""{"success":true,"action":"{{action}}","hostname":"staging.etiki.ge"}""")));

        var result = await verifier.VerifyAsync("test-token", action, "203.0.113.10");

        result.Should().Be(TurnstileVerificationResult.Verified);
    }

    [Theory]
    [InlineData(TurnstileActions.AuthLogin)]
    [InlineData(TurnstileActions.AuthRegister)]
    [InlineData(TurnstileActions.AuthResendVerification)]
    public async Task Verify_ShouldRequireConsoleHostname_ForAuthActions(string action)
    {
        var verifier = CreateVerifier((_, _) => Task.FromResult(JsonResponse(
            HttpStatusCode.OK,
            $$"""{"success":true,"action":"{{action}}","hostname":"console.etiki.ge"}""")));

        var result = await verifier.VerifyAsync("test-token", action, "203.0.113.10");

        result.Should().Be(TurnstileVerificationResult.Verified);
    }

    [Fact]
    public async Task Verify_ShouldRejectPublicHostname_ForAuthAction()
    {
        var verifier = CreateVerifier((_, _) => Task.FromResult(JsonResponse(
            HttpStatusCode.OK,
            """{"success":true,"action":"auth_login","hostname":"staging.etiki.ge"}""")));

        var result = await verifier.VerifyAsync(
            "test-token", TurnstileActions.AuthLogin, "203.0.113.10");

        result.Should().Be(TurnstileVerificationResult.Rejected);
    }

    [Fact]
    public async Task Verify_ShouldFailClosed_WhenProviderIsUnavailable()
    {
        var verifier = CreateVerifier((_, _) =>
            Task.FromResult(JsonResponse(HttpStatusCode.ServiceUnavailable, "{}")));

        var result = await verifier.VerifyAsync("test-token", TurnstileActions.BookingSubmit, null);

        result.Should().Be(TurnstileVerificationResult.Unavailable);
    }

    [Fact]
    public async Task Verify_ShouldFailClosed_WhenConfigurationIsMissing()
    {
        var handler = new DelegateHandler((_, _) =>
            throw new InvalidOperationException("HTTP should not be called without configuration."));
        var verifier = new TurnstileVerifier(
            new HttpClient(handler) { BaseAddress = new Uri("https://challenges.cloudflare.com/") },
            Options.Create(new TurnstileOptions()),
            NullLogger<TurnstileVerifier>.Instance);

        var result = await verifier.VerifyAsync("test-token", TurnstileActions.BookingSubmit, null);

        result.Should().Be(TurnstileVerificationResult.Unavailable);
    }

    private static TurnstileVerifier CreateVerifier(
        Func<HttpRequestMessage, CancellationToken, Task<HttpResponseMessage>> handler) => new(
        new HttpClient(new DelegateHandler(handler))
        {
            BaseAddress = new Uri("https://challenges.cloudflare.com/"),
        },
        Options.Create(new TurnstileOptions
        {
            SecretKey = "test-secret",
            PublicHostname = "staging.etiki.ge",
            ConsoleHostname = "console.etiki.ge",
        }),
        NullLogger<TurnstileVerifier>.Instance);

    private static HttpResponseMessage JsonResponse(HttpStatusCode status, string json) => new(status)
    {
        Content = new StringContent(json, System.Text.Encoding.UTF8, "application/json"),
    };

    private sealed class DelegateHandler(
        Func<HttpRequestMessage, CancellationToken, Task<HttpResponseMessage>> handler)
        : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(
            HttpRequestMessage request,
            CancellationToken cancellationToken) => handler(request, cancellationToken);
    }
}
