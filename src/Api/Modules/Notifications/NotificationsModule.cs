using Api.Infrastructure.Outbox;
using Microsoft.Extensions.Options;

namespace Api.Modules.Notifications;

public static class NotificationsModule
{
    public static IServiceCollection AddNotificationsModule(
        this IServiceCollection services, IConfiguration configuration)
    {
        services.AddOptions<TelegramOptions>()
            .Bind(configuration.GetSection(TelegramOptions.SectionName))
            .Validate(options => options.LinkCodeLifetimeMinutes > 0,
                "Telegram:LinkCodeLifetimeMinutes must be greater than zero.")
            .Validate(options => IsValidWebhookSecret(options.WebhookSecret),
                "Telegram:WebhookSecret must contain 1-256 letters, digits, underscores, or hyphens.")
            .ValidateOnStart();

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
        services.AddScoped<IOutboxMessageHandler, TelegramOfferStatusHandler>();
        services.AddScoped<ITelegramLinkService, TelegramLinkService>();
        services.AddScoped<TelegramWebhookService>();

        return services;
    }

    private static bool IsValidWebhookSecret(string? secret) =>
        string.IsNullOrWhiteSpace(secret)
        || secret.Length <= 256 && secret.All(character =>
            char.IsAsciiLetterOrDigit(character) || character is '_' or '-');
}
