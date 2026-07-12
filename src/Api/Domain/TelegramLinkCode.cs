namespace Api.Domain;

/// <summary>
/// Short-lived proof that an authenticated driver initiated a Telegram link.
/// Only the SHA-256 hash is persisted; redemption deletes the row.
/// </summary>
public sealed class TelegramLinkCode
{
    public long Id { get; set; }

    public long DriverId { get; set; }

    public Driver Driver { get; set; } = null!;

    public string CodeHash { get; set; } = null!;

    public DateTime ExpiresAtUtc { get; set; }

    public DateTime CreatedAtUtc { get; set; } = DateTime.UtcNow;
}
