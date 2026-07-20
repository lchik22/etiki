using Api.Infrastructure;
using Api.Infrastructure.Outbox;
using Api.Modules.Booking;
using Microsoft.Extensions.Options;

namespace Api.Modules.Notifications;

public static class NotificationsModule
{
    public static IServiceCollection AddNotificationsModule(
        this IServiceCollection services, IConfiguration configuration)
    {
        services.AddOptions<ReceiptOptions>()
            .Bind(configuration.GetSection(ReceiptOptions.SectionName))
            .Validate(options => !string.IsNullOrWhiteSpace(options.SellerLegalName),
                "Receipt:SellerLegalName is required.")
            .Validate(options => !string.IsNullOrWhiteSpace(options.SellerTaxId),
                "Receipt:SellerTaxId is required.")
            .Validate(options => !string.IsNullOrWhiteSpace(options.SellerLegalAddress),
                "Receipt:SellerLegalAddress is required.")
            .ValidateOnStart();

        services.AddOptions<TelegramOptions>()
            .Bind(configuration.GetSection(TelegramOptions.SectionName))
            .Validate(options => options.LinkCodeLifetimeMinutes > 0,
                "Telegram:LinkCodeLifetimeMinutes must be greater than zero.")
            .Validate(options => IsValidWebhookSecret(options.WebhookSecret),
                "Telegram:WebhookSecret must contain 1-256 letters, digits, underscores, or hyphens.")
            .Validate(options => options.OpsChatId is null or not 0,
                "Telegram:OpsChatId cannot be zero.")
            .Validate(options => string.IsNullOrWhiteSpace(options.BotToken) == (options.OpsChatId is null),
                "Telegram:BotToken and Telegram:OpsChatId must be configured together.")
            .ValidateOnStart();

        if (!string.IsNullOrWhiteSpace(configuration["Email:BrevoApiKey"]))
        {
            services.AddHttpClient<IEmailSender, BrevoEmailSender>();
        }
        else
        {
            services.AddScoped<IEmailSender, LoggingEmailSender>();
        }

        services.AddSingleton<ITelegramBotClient>(provider => new TelegramBotClient(
            provider.GetRequiredService<IOptions<TelegramOptions>>(),
            new HttpClient { BaseAddress = new Uri("https://api.telegram.org/") }));
        if (string.IsNullOrWhiteSpace(configuration["Telegram:OpsChatId"]))
        {
            services.AddSingleton<IOpsAlerter, LoggingOpsAlerter>();
        }
        else
        {
            services.AddSingleton<IOpsAlerter, TelegramOpsAlerter>();
        }

        services.AddScoped<IOutboxMessageHandler, TelegramDispatchOfferHandler>();
        services.AddScoped<IOutboxMessageHandler, TelegramDispatchReminderHandler>();
        services.AddScoped<IOutboxMessageHandler, TelegramOfferStatusHandler>();
        services.AddScoped<IOutboxMessageHandler, TelegramTripReminderHandler>();
        services.AddScoped<IOutboxMessageHandler, TelegramOpsAlertHandler>();
        services.AddScoped<IOutboxMessageHandler, TelegramCustomTripRequestHandler>();
        services.AddScoped<IOutboxMessageHandler, TelegramDriverApplicationHandler>();
        foreach (var messageType in BookingEmailOutboxHandler.MessageTypes)
        {
            services.AddScoped<IOutboxMessageHandler>(provider =>
                new BookingEmailOutboxHandler(
                    messageType,
                    provider.GetRequiredService<AppDbContext>(),
                    provider.GetRequiredService<IEmailSender>(),
                    provider.GetRequiredService<IBookingManageLinkService>(),
                    provider.GetRequiredService<IOptions<ReceiptOptions>>()));
        }
        services.AddScoped<ITelegramLinkService, TelegramLinkService>();
        services.AddScoped<TelegramWebhookService>();

        return services;
    }

    private static bool IsValidWebhookSecret(string? secret) =>
        string.IsNullOrWhiteSpace(secret)
        || secret.Length <= 256 && secret.All(character =>
            char.IsAsciiLetterOrDigit(character) || character is '_' or '-');
}
