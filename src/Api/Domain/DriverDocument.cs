namespace Api.Domain;

public enum DriverDocumentType
{
    IdentityDocument = 1,
    DrivingLicence = 2,
    VehicleRegistration = 3,
    VehicleInsurance = 4,
    VehiclePhoto = 5,
    Agreement = 6,
}

public enum DriverDocumentStatus
{
    Pending = 1,
    Approved = 2,
    Rejected = 3,
}

/// <summary>
/// A vetting document. The file lives in the private docs bucket and is reachable
/// only through short-lived signed URLs issued to admins — this row stores the
/// object key, never a URL or the content.
/// </summary>
public class DriverDocument
{
    public long Id { get; set; }

    public long DriverId { get; set; }

    public Driver Driver { get; set; } = null!;

    public DriverDocumentType Type { get; set; }

    /// <summary>Object key in the private docs bucket.</summary>
    public string FileKey { get; set; } = null!;

    public DriverDocumentStatus Status { get; set; } = DriverDocumentStatus.Pending;

    /// <summary>Admin user who reviewed the document.</summary>
    public long? ReviewedByUserId { get; set; }

    public AppUser? ReviewedBy { get; set; }

    public DateTime? ReviewedAtUtc { get; set; }

    public DateTime CreatedAtUtc { get; set; } = DateTime.UtcNow;

    public DateTime UpdatedAtUtc { get; set; } = DateTime.UtcNow;
}
