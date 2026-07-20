using Api.Infrastructure;
using Api.Infrastructure.RateLimiting;

namespace Api.Modules.Ops;

/// <summary>
/// The public lead-capture forms. These are the only anonymous routes this
/// module owns; everything under /api/v1/ops stays administrator-only.
/// </summary>
public static class LeadEndpoints
{
    public static IEndpointRouteBuilder MapLeadEndpoints(this IEndpointRouteBuilder app)
    {
        app.MapPost("/api/v1/custom-trip-requests", SubmitCustomTripRequest)
            .WithValidation<CustomTripRequestSubmission>()
            .RequireRateLimiting(RateLimitPolicies.PublicForm);
        app.MapPost("/api/v1/driver-applications", SubmitDriverApplication)
            .WithValidation<DriverApplicationSubmission>()
            .RequireRateLimiting(RateLimitPolicies.PublicForm);

        return app;
    }

    private static async Task<IResult> SubmitCustomTripRequest(
        CustomTripRequestSubmission request,
        HttpContext httpContext,
        ILeadSubmissionService submissionService,
        CancellationToken cancellationToken)
    {
        var outcome = await submissionService.SubmitCustomTripRequestAsync(
            request,
            httpContext.Connection.RemoteIpAddress?.ToString(),
            cancellationToken);
        return SubmissionResult(outcome);
    }

    private static async Task<IResult> SubmitDriverApplication(
        DriverApplicationSubmission request,
        HttpContext httpContext,
        ILeadSubmissionService submissionService,
        CancellationToken cancellationToken)
    {
        var outcome = await submissionService.SubmitDriverApplicationAsync(
            request,
            httpContext.Connection.RemoteIpAddress?.ToString(),
            cancellationToken);
        return SubmissionResult(outcome);
    }

    /// <summary>
    /// Accepted rather than Created: the submission is recorded and a human picks
    /// it up, but it exposes no resource the submitter can fetch.
    /// </summary>
    private static IResult SubmissionResult(LeadSubmissionOutcome outcome) => outcome switch
    {
        LeadSubmissionOutcome.Submitted => TypedResults.Accepted((string?)null),
        LeadSubmissionOutcome.VerificationRejected => TypedResults.Problem(
            title: "Verification failed.",
            detail: "Complete the verification challenge again and resubmit.",
            statusCode: StatusCodes.Status400BadRequest),
        LeadSubmissionOutcome.VerificationUnavailable => TypedResults.Problem(
            title: "Verification is temporarily unavailable.",
            detail: "Nothing was submitted. Please try again shortly.",
            statusCode: StatusCodes.Status503ServiceUnavailable),
        _ => throw new ArgumentOutOfRangeException(nameof(outcome), outcome, null),
    };
}
