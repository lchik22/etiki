namespace Api.Modules.Ops;

public static class OpsEndpoints
{
    public static IEndpointRouteBuilder MapOpsEndpoints(this IEndpointRouteBuilder app)
    {
        var group = app.MapGroup("/api/v1/ops");

        // Verifies the error-monitoring pipeline end to end (unhandled exception -> Sentry event).
        // Must move behind admin authorization as soon as authentication exists.
        group.MapGet("/throw", () =>
        {
            throw new InvalidOperationException("Deliberate test exception for error monitoring.");
        });

        return app;
    }
}
