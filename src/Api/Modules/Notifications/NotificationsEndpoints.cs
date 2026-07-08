namespace Api.Modules.Notifications;

public static class NotificationsEndpoints
{
    public static IEndpointRouteBuilder MapNotificationsEndpoints(this IEndpointRouteBuilder app)
    {
        // Telegram webhook and notification endpoints are added with the notifications feature.
        return app;
    }
}
