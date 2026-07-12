namespace Api.Modules.Notifications;

public static class NotificationsModule
{
    public static IServiceCollection AddNotificationsModule(
        this IServiceCollection services, IConfiguration configuration)
    {
        if (!string.IsNullOrWhiteSpace(configuration["Email:BrevoApiKey"]))
        {
            services.AddHttpClient<IEmailSender, BrevoEmailSender>();
        }
        else
        {
            services.AddScoped<IEmailSender, LoggingEmailSender>();
        }

        // Until the Telegram ops channel exists, alerts are only as loud as the
        // application log; the sender swaps in when that channel is wired.
        services.AddSingleton<IOpsAlerter, LoggingOpsAlerter>();

        return services;
    }
}
