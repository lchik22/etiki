using Api.Modules.Identity;

namespace Api.Modules.Ops;

public static class OpsEndpoints
{
    public static IEndpointRouteBuilder MapOpsEndpoints(this IEndpointRouteBuilder app)
    {
        // Every operational endpoint is administrator-only.
        var group = app.MapGroup("/api/v1/ops").RequireAuthorization(AuthPolicies.Admin);

        // Minimal authenticated probe: proves token issuance and role enforcement
        // end to end without side effects.
        group.MapGet("/ping", () => TypedResults.NoContent());

        // Verifies the error-monitoring pipeline end to end (unhandled exception -> Sentry event).
        group.MapGet("/throw", () =>
        {
            throw new InvalidOperationException("Deliberate test exception for error monitoring.");
        });

        return app;
    }
}
