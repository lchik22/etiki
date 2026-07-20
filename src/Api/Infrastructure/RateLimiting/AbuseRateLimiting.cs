using System.Globalization;
using System.Threading.RateLimiting;
using Microsoft.AspNetCore.RateLimiting;

namespace Api.Infrastructure.RateLimiting;

public static class RateLimitPolicies
{
    public const string Authentication = "authentication";

    public const string BookingSubmit = "booking-submit";

    public const string PublicForm = "public-form";
}

public sealed class AbuseRateLimitOptions
{
    public const string SectionName = "RateLimiting";

    public int WindowSeconds { get; set; } = 60;

    public int AuthenticationPermitLimit { get; set; } = 5;

    public int BookingSubmitPermitLimit { get; set; } = 3;

    public int PublicFormPermitLimit { get; set; } = 5;

    public bool IsValid() => WindowSeconds > 0
        && AuthenticationPermitLimit > 0
        && BookingSubmitPermitLimit > 0
        && PublicFormPermitLimit > 0;
}

public static class AbuseRateLimitingRegistration
{
    public static IServiceCollection AddAbuseRateLimiting(
        this IServiceCollection services,
        IConfiguration configuration)
    {
        var settings = configuration
            .GetSection(AbuseRateLimitOptions.SectionName)
            .Get<AbuseRateLimitOptions>() ?? new AbuseRateLimitOptions();

        services.AddOptions<AbuseRateLimitOptions>()
            .Bind(configuration.GetSection(AbuseRateLimitOptions.SectionName))
            .Validate(options => options.IsValid(), "Rate-limiting limits and window must be positive.")
            .ValidateOnStart();

        services.AddRateLimiter(options =>
        {
            options.RejectionStatusCode = StatusCodes.Status429TooManyRequests;
            options.OnRejected = async (context, _) =>
            {
                if (context.Lease.TryGetMetadata(MetadataName.RetryAfter, out var retryAfter))
                {
                    context.HttpContext.Response.Headers.RetryAfter = Math.Ceiling(
                        retryAfter.TotalSeconds).ToString(CultureInfo.InvariantCulture);
                }

                await Results.Problem(
                    title: "Too many requests.",
                    detail: "Wait before trying this action again.",
                    statusCode: StatusCodes.Status429TooManyRequests)
                    .ExecuteAsync(context.HttpContext);
            };

            options.AddPolicy(
                RateLimitPolicies.Authentication,
                context => FixedWindow(
                    ClientPartition(context),
                    settings.AuthenticationPermitLimit,
                    settings.WindowSeconds));
            options.AddPolicy(
                RateLimitPolicies.BookingSubmit,
                context => FixedWindow(
                    ClientPartition(context),
                    settings.BookingSubmitPermitLimit,
                    settings.WindowSeconds));
            options.AddPolicy(
                RateLimitPolicies.PublicForm,
                context => FixedWindow(
                    ClientPartition(context),
                    settings.PublicFormPermitLimit,
                    settings.WindowSeconds));
        });

        return services;
    }

    private static RateLimitPartition<string> FixedWindow(
        string partitionKey,
        int permitLimit,
        int windowSeconds) => RateLimitPartition.GetFixedWindowLimiter(
            partitionKey,
            _ => new FixedWindowRateLimiterOptions
            {
                AutoReplenishment = true,
                PermitLimit = permitLimit,
                QueueLimit = 0,
                Window = TimeSpan.FromSeconds(windowSeconds),
            });

    private static string ClientPartition(HttpContext context) =>
        context.Connection.RemoteIpAddress?.ToString() ?? "unknown";
}
