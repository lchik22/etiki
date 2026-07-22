using Api.Domain;
using Api.Infrastructure;
using Microsoft.Extensions.Options;

namespace Api.Modules.Compliance;

public interface IConsentRecorder
{
    void AddSignupConsent(AppUser user);

    void AddBookingConsent(Api.Domain.Booking booking, string subjectEmail);
}

/// <summary>
/// Adds both independently versioned policy records to the caller's unit of
/// work. The caller owns SaveChanges and the surrounding subject transaction.
/// </summary>
public sealed class ConsentRecorder(
    AppDbContext db,
    IOptions<ComplianceOptions> options,
    TimeProvider timeProvider) : IConsentRecorder
{
    private readonly ComplianceOptions _options = options.Value;

    public void AddSignupConsent(AppUser user)
    {
        var atUtc = timeProvider.GetUtcNow().UtcDateTime;
        db.ConsentRecords.AddRange(
            Build(ConsentKind.Terms, ConsentContext.Signup, _options.TermsPolicyVersion, atUtc,
                subjectUser: user),
            Build(ConsentKind.Privacy, ConsentContext.Signup, _options.PrivacyPolicyVersion, atUtc,
                subjectUser: user));
    }

    public void AddBookingConsent(Api.Domain.Booking booking, string subjectEmail)
    {
        var atUtc = timeProvider.GetUtcNow().UtcDateTime;
        var normalizedEmail = subjectEmail.Trim().ToUpperInvariant();
        db.ConsentRecords.AddRange(
            Build(ConsentKind.Terms, ConsentContext.Booking, _options.TermsPolicyVersion, atUtc,
                booking: booking, subjectEmail: normalizedEmail),
            Build(ConsentKind.Privacy, ConsentContext.Booking, _options.PrivacyPolicyVersion, atUtc,
                booking: booking, subjectEmail: normalizedEmail));
    }

    private static ConsentRecord Build(
        ConsentKind kind,
        ConsentContext context,
        string policyVersion,
        DateTime atUtc,
        AppUser? subjectUser = null,
        Api.Domain.Booking? booking = null,
        string? subjectEmail = null) => new()
        {
            Kind = kind,
            Context = context,
            PolicyVersion = policyVersion,
            SubjectUser = subjectUser,
            Booking = booking,
            SubjectEmail = subjectEmail,
            AtUtc = atUtc,
        };
}
