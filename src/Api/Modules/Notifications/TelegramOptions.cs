namespace Api.Modules.Notifications;

public sealed class TelegramOptions
{
    public const string SectionName = "Telegram";

    public string? BotToken { get; set; }

    public string? BotUsername { get; set; }

    public string? WebhookSecret { get; set; }

    public long? OpsChatId { get; set; }

    public int LinkCodeLifetimeMinutes { get; set; } = 10;
}
