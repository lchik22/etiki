namespace Api.Domain;

public enum ConsentKind
{
    Terms = 1,
    Privacy = 2,
}

public enum ConsentContext
{
    Signup = 1,
    Booking = 2,
}

/// <summary>
/// Append-only evidence that a subject affirmatively accepted one exact policy
/// version. The subject shape is constrained by context: signup points to an
/// account, while booking points to a booking and its normalized contact email.
/// </summary>
public class ConsentRecord
{
    public const string SubjectConstraintName = "CK_ConsentRecords_SubjectByContext";

    public long Id { get; set; }

    public ConsentKind Kind { get; set; }

    public ConsentContext Context { get; set; }

    public string PolicyVersion { get; set; } = null!;

    public long? SubjectUserId { get; set; }

    public AppUser? SubjectUser { get; set; }

    public long? BookingId { get; set; }

    public Booking? Booking { get; set; }

    /// <summary>
    /// Case-normalized booking contact address. Null for signup consent because
    /// the account reference identifies that subject without duplicating PII.
    /// </summary>
    public string? SubjectEmail { get; set; }

    public DateTime AtUtc { get; set; }
}
