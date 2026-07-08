namespace Api.Modules.Payments;

public static class PaymentsEndpoints
{
    public static IEndpointRouteBuilder MapPaymentsEndpoints(this IEndpointRouteBuilder app)
    {
        // Checkout, provider callbacks, refunds, and payout endpoints are added with the payments feature.
        return app;
    }
}
