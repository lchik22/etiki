namespace Api.Domain;

public enum AuditAction
{
    Created = 1,
    Updated = 2,
    Deleted = 3,
}

/// <summary>
/// One audited admin mutation of a catalog or driver entity. Rows are written
/// automatically on save for an explicit allowlist of entity types; the diff is
/// redacted at write time (contact values masked, storage keys and secrets never
/// stored) so the audit trail can never become a second PII store.
/// </summary>
public class AuditLogEntry
{
    public long Id { get; set; }

    /// <summary>Acting user; null when the change ran outside an authenticated request (seeding, CLI).</summary>
    public long? AdminUserId { get; set; }

    public AppUser? AdminUser { get; set; }

    public AuditAction Action { get; set; }

    /// <summary>Entity type name (e.g. "Place").</summary>
    public string Entity { get; set; } = null!;

    public long EntityId { get; set; }

    /// <summary>
    /// Redacted change set: created/deleted rows carry field values, updates carry
    /// per-field from/to pairs.
    /// </summary>
    public string DiffJson { get; set; } = null!;

    public DateTime AtUtc { get; set; }
}
