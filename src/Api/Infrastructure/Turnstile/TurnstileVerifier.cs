using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.Extensions.Options;

namespace Api.Infrastructure.Turnstile;

public enum TurnstileVerificationResult
{
    Verified,
    Rejected,
    Unavailable,
}

public interface ITurnstileVerifier
{
    /// <summary>
    /// Verifies a widget token against the action the calling endpoint expects.
    /// A token minted for a different form, or for another hostname, is rejected.
    /// </summary>
    Task<TurnstileVerificationResult> VerifyAsync(
        string token,
        string expectedAction,
        string? remoteIp,
        CancellationToken cancellationToken = default);
}

/// <summary>
/// The action each public form declares on its widget. Verification requires the
/// token's action to match the endpoint that received it, so a token minted on
/// one form cannot be spent on another.
/// </summary>
public static class TurnstileActions
{
    public const string AuthLogin = "auth_login";

    public const string AuthRegister = "auth_register";

    public const string AuthResendVerification = "auth_resend_verification";

    public const string BookingSubmit = "booking_submit";

    public const string CustomTripSubmit = "custom_trip_submit";

    public const string DriverApplicationSubmit = "driver_application_submit";
}

public sealed class TurnstileOptions
{
    public const string SectionName = "Turnstile";

    public string SecretKey { get; set; } = string.Empty;

    public string PublicHostname { get; set; } = string.Empty;

    public string ConsoleHostname { get; set; } = string.Empty;

    public string? ExpectedHostnameFor(string action) => action switch
    {
        TurnstileActions.AuthLogin
            or TurnstileActions.AuthRegister
            or TurnstileActions.AuthResendVerification => ConsoleHostname,
        TurnstileActions.BookingSubmit
            or TurnstileActions.CustomTripSubmit
            or TurnstileActions.DriverApplicationSubmit => PublicHostname,
        _ => null,
    };
}

public static class TurnstileRegistration
{
    public static IServiceCollection AddTurnstile(
        this IServiceCollection services,
        IConfiguration configuration,
        IHostEnvironment environment)
    {
        var publicBaseUrl = configuration["App:PublicBaseUrl"];
        var consoleBaseUrl = configuration["App:ConsoleBaseUrl"];
        services.AddOptions<TurnstileOptions>()
            .Bind(configuration.GetSection(TurnstileOptions.SectionName))
            .PostConfigure(options =>
            {
                if (Uri.TryCreate(publicBaseUrl, UriKind.Absolute, out var uri))
                {
                    options.PublicHostname = uri.Host;
                }
                if (Uri.TryCreate(consoleBaseUrl, UriKind.Absolute, out uri))
                {
                    options.ConsoleHostname = uri.Host;
                }
            });

        if (environment.IsDevelopment())
        {
            services.AddSingleton<ITurnstileVerifier, DevelopmentTurnstileVerifier>();
        }
        else
        {
            services.AddHttpClient<ITurnstileVerifier, TurnstileVerifier>(client =>
            {
                client.BaseAddress = new Uri("https://challenges.cloudflare.com/");
                client.Timeout = TimeSpan.FromSeconds(10);
            });
        }

        return services;
    }
}

/// <summary>Development-only verifier; request validation still requires a non-empty token.</summary>
public sealed class DevelopmentTurnstileVerifier : ITurnstileVerifier
{
    public Task<TurnstileVerificationResult> VerifyAsync(
        string token,
        string expectedAction,
        string? remoteIp,
        CancellationToken cancellationToken = default) =>
        Task.FromResult(TurnstileVerificationResult.Verified);
}

public sealed class TurnstileVerifier(
    HttpClient httpClient,
    IOptions<TurnstileOptions> options,
    ILogger<TurnstileVerifier> logger) : ITurnstileVerifier
{
    public async Task<TurnstileVerificationResult> VerifyAsync(
        string token,
        string expectedAction,
        string? remoteIp,
        CancellationToken cancellationToken = default)
    {
        var expectedHostname = options.Value.ExpectedHostnameFor(expectedAction);
        if (string.IsNullOrWhiteSpace(options.Value.SecretKey)
            || string.IsNullOrWhiteSpace(expectedHostname))
        {
            logger.LogError("Turnstile verification is not configured");
            return TurnstileVerificationResult.Unavailable;
        }

        try
        {
            using var response = await httpClient.PostAsJsonAsync(
                "turnstile/v0/siteverify",
                new SiteverifyRequest(options.Value.SecretKey, token, remoteIp),
                cancellationToken);
            if (!response.IsSuccessStatusCode)
            {
                logger.LogWarning("Turnstile verification service returned a non-success response");
                return TurnstileVerificationResult.Unavailable;
            }

            var result = await response.Content.ReadFromJsonAsync<SiteverifyResponse>(cancellationToken);
            if (result is null)
            {
                logger.LogWarning("Turnstile verification service returned an unreadable response");
                return TurnstileVerificationResult.Unavailable;
            }

            var contextMatches = string.Equals(
                    result.Action,
                    expectedAction,
                    StringComparison.Ordinal)
                && string.Equals(
                    result.Hostname,
                    expectedHostname,
                    StringComparison.OrdinalIgnoreCase);
            return result.Success && contextMatches
                ? TurnstileVerificationResult.Verified
                : TurnstileVerificationResult.Rejected;
        }
        catch (TaskCanceledException ex) when (!cancellationToken.IsCancellationRequested)
        {
            logger.LogWarning(ex, "Turnstile verification service could not be reached");
            return TurnstileVerificationResult.Unavailable;
        }
        catch (Exception ex) when (ex is HttpRequestException or JsonException)
        {
            logger.LogWarning(ex, "Turnstile verification service could not be reached");
            return TurnstileVerificationResult.Unavailable;
        }
    }

    private sealed record SiteverifyRequest(
        [property: JsonPropertyName("secret")] string Secret,
        [property: JsonPropertyName("response")] string Response,
        [property: JsonPropertyName("remoteip")]
        [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
        string? RemoteIp);

    private sealed record SiteverifyResponse(
        [property: JsonPropertyName("success")] bool Success,
        [property: JsonPropertyName("action")] string? Action,
        [property: JsonPropertyName("hostname")] string? Hostname);
}
