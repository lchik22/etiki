using Api.Domain;

namespace Api.Infrastructure.Auditing;

/// <summary>
/// Defines exactly what the audit interceptor records. Auditing is opt-in per
/// entity type: anything not allowlisted here is never diffed, so adding a new
/// entity cannot silently start logging its fields.
/// </summary>
public static class AuditPolicy
{
    /// <summary>
    /// Field values replaced with <see cref="Mask"/> in every diff. Contact values
    /// are masked so the audit trail stays out of scope for account-erasure
    /// requests; storage object keys are masked because the row id is enough to
    /// locate a document and the key would let anyone with audit access construct
    /// a fetch.
    /// </summary>
    public const string Mask = "***";

    /// <summary>
    /// Fields dropped from every diff regardless of type: secrets and credential
    /// material must never be stored, and bookkeeping timestamps are noise.
    /// </summary>
    private static readonly string[] NeverLoggedNameParts =
        ["password", "secret", "token", "hash"];

    private static readonly string[] IgnoredEverywhere = ["CreatedAtUtc", "UpdatedAtUtc"];

    private static readonly Dictionary<Type, string[]> MaskedFields = new()
    {
        // Applicant contact details are PII from an unauthenticated public form.
        [typeof(DriverApplication)] = [nameof(DriverApplication.Name), nameof(DriverApplication.Phone), nameof(DriverApplication.Email)],
        // As above: contact details from an unauthenticated public form.
        [typeof(CustomTripRequest)] =
        [
            nameof(CustomTripRequest.Name),
            nameof(CustomTripRequest.Phone),
            nameof(CustomTripRequest.Email),
            nameof(CustomTripRequest.Description),
        ],
        // The chat id is the driver's private dispatch channel.
        [typeof(Driver)] = [nameof(Driver.TelegramChatId)],
        // The row id identifies a document; the storage key stays out of the trail.
        [typeof(DriverDocument)] = [nameof(DriverDocument.FileKey)],
        // The trail records that the body changed, not a copy of every revision:
        // a full document per edit would make the audit log a second content store.
        [typeof(ContentPage)] = [nameof(ContentPage.BodyMarkdown)],
        // Traveler-authored prose may contain personal details; moderation
        // history needs the state change, not a second copy of that prose.
        [typeof(Review)] = [nameof(Review.Text), nameof(Review.RejectionReason)],
    };

    private static readonly HashSet<Type> AuditedTypes =
    [
        typeof(Place),
        typeof(PlaceDriveTime),
        typeof(RouteProduct),
        typeof(RouteStop),
        typeof(AddOn),
        typeof(PriceMatrixEntry),
        typeof(Driver),
        typeof(Vehicle),
        typeof(DriverDocument),
        typeof(DriverApplication),
        typeof(CustomTripRequest),
        typeof(DriverAvailabilityBlock),
        typeof(ContentPage),
        typeof(Refund),
        typeof(Payout),
        typeof(Review),
        typeof(TravelerErasure),
    ];

    public static bool IsAudited(Type entityType) => AuditedTypes.Contains(entityType);

    /// <summary>A field the diff must not contain at all.</summary>
    public static bool IsExcluded(string propertyName) =>
        IgnoredEverywhere.Contains(propertyName)
        || NeverLoggedNameParts.Any(part =>
            propertyName.Contains(part, StringComparison.OrdinalIgnoreCase));

    /// <summary>A field whose value is recorded as <see cref="Mask"/>, keeping the fact of the change.</summary>
    public static bool IsMasked(Type entityType, string propertyName) =>
        MaskedFields.TryGetValue(entityType, out var fields) && fields.Contains(propertyName);
}
