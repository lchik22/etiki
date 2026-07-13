using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.Extensions.Options;

namespace Api.Modules.Booking;

public enum TurnstileVerificationResult
{
    Verified,
    Rejected,
    Unavailable,
}

public interface ITurnstileVerifier
{
    Task<TurnstileVerificationResult> VerifyAsync(
        string token,
        string? remoteIp,
        CancellationToken cancellationToken = default);
}

public sealed class TurnstileOptions
{
    public const string SectionName = "Turnstile";

    public const string BookingSubmitAction = "booking_submit";

    public string SecretKey { get; set; } = string.Empty;

    public string ExpectedHostname { get; set; } = string.Empty;
}

public static class TurnstileRegistration
{
    public static IServiceCollection AddTurnstile(
        this IServiceCollection services,
        IConfiguration configuration,
        IHostEnvironment environment)
    {
        var publicBaseUrl = configuration["App:PublicBaseUrl"];
        services.AddOptions<TurnstileOptions>()
            .Bind(configuration.GetSection(TurnstileOptions.SectionName))
            .PostConfigure(options =>
            {
                if (Uri.TryCreate(publicBaseUrl, UriKind.Absolute, out var uri))
                {
                    options.ExpectedHostname = uri.Host;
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
        string? remoteIp,
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(options.Value.SecretKey)
            || string.IsNullOrWhiteSpace(options.Value.ExpectedHostname))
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
                    TurnstileOptions.BookingSubmitAction,
                    StringComparison.Ordinal)
                && string.Equals(
                    result.Hostname,
                    options.Value.ExpectedHostname,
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
