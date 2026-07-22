namespace Api.Domain;

public enum DriverStatus
{
    Applied = 1,
    Vetting = 2,
    Active = 3,
    Suspended = 4,

    /// <summary>Terminal departure from the platform; private-document retention starts here.</summary>
    Offboarded = 5,
}

/// <summary>
/// A driver on the platform. Only <see cref="DriverStatus.Active"/> drivers are
/// publicly listed and eligible for dispatch.
/// </summary>
public class Driver
{
    public const string ActivePhotoConstraintName = "CK_Drivers_ActiveRequiresPhoto";
    public const string OffboardedTimestampConstraintName = "CK_Drivers_OffboardedTimestamp";

    public long Id { get; set; }

    /// <summary>
    /// Linked console account. Null while the record is being vetted before
    /// credentials are provisioned, or after the account is erased.
    /// </summary>
    public long? UserId { get; set; }

    public AppUser? User { get; set; }

    public string DisplayName { get; set; } = null!;

    public string? BioEn { get; set; }

    public string[] Languages { get; set; } = [];

    /// <summary>Object key in the public media bucket, never a full URL.</summary>
    public string? Photo { get; set; }

    /// <summary>Commission percentage overriding the platform default; null = default applies.</summary>
    public decimal? CommissionPctOverride { get; set; }

    public DriverStatus Status { get; set; } = DriverStatus.Applied;

    /// <summary>Telegram chat linked via one-time deep-link code; null until linked.</summary>
    public long? TelegramChatId { get; set; }

    /// <summary>
    /// Vetting check with no document trail: the onboarding interview happened.
    /// Required before activation.
    /// </summary>
    public DateTime? InterviewDoneAtUtc { get; set; }

    /// <summary>
    /// Vetting check with no document trail: the driver accepted the platform
    /// price matrix. Required before activation.
    /// </summary>
    public DateTime? PriceMatrixSignedOffAtUtc { get; set; }

    /// <summary>Anchor for the configured private-document retention window.</summary>
    public DateTime? OffboardedAtUtc { get; set; }

    public List<Vehicle> Vehicles { get; set; } = [];

    public DateTime CreatedAtUtc { get; set; } = DateTime.UtcNow;

    public DateTime UpdatedAtUtc { get; set; } = DateTime.UtcNow;

    public static bool HasProfilePhoto(string? photo) => !string.IsNullOrWhiteSpace(photo);
}
