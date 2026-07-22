namespace Api.Domain;

/// <summary>
/// An exact object deletion that the isolated backup runner must apply to its
/// copy. General source deletions never propagate; only these durable records do.
/// </summary>
public class StorageDeletionTombstone
{
    public const string SafeTargetConstraintName = "CK_StorageDeletionTombstones_SafeTarget";

    public long Id { get; set; }

    public string Bucket { get; set; } = null!;

    public string ObjectKey { get; set; } = null!;

    public string Reason { get; set; } = null!;

    public DateTime CreatedAtUtc { get; set; }

    public DateTime? OffsiteDeletedAtUtc { get; set; }
}
