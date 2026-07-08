namespace Api.Modules.Booking;

public static class BookingEndpoints
{
    public static IEndpointRouteBuilder MapBookingEndpoints(this IEndpointRouteBuilder app)
    {
        // Quote, submit, manage, and dispatch endpoints are added with the booking feature.
        return app;
    }
}
