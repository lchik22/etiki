using Api.Infrastructure.Outbox;
using Microsoft.Extensions.Options;

namespace Api.Modules.Notifications;

public static class NotificationsModule
{
    public static IServiceCollection AddNotificationsModule(
        this IServiceCollection services, IConfiguration configuration)
    {
        services.Configure<TelegramOptions>(configuration.GetSection(TelegramOptions.SectionName));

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
        services.AddSingleton<ITelegramBotClient>(provider => new TelegramBotClient(
            provider.GetRequiredService<IOptions<TelegramOptions>>(),
            new HttpClient { BaseAddress = new Uri("https://api.telegram.org/") }));
        services.AddScoped<IOutboxMessageHandler, TelegramDispatchOfferHandler>();

        return services;
    }
}
