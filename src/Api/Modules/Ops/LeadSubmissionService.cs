using Api.Domain;
using Api.Infrastructure;
using Api.Infrastructure.Outbox;
using Api.Infrastructure.Turnstile;

namespace Api.Modules.Ops;

public enum LeadSubmissionOutcome
{
    Submitted,
    VerificationRejected,
    VerificationUnavailable,
}

public interface ILeadSubmissionService
{
    Task<LeadSubmissionOutcome> SubmitCustomTripRequestAsync(
        CustomTripRequestSubmission request,
        string? remoteIp,
        CancellationToken cancellationToken = default);

    Task<LeadSubmissionOutcome> SubmitDriverApplicationAsync(
        DriverApplicationSubmission request,
        string? remoteIp,
        CancellationToken cancellationToken = default);
}

/// <summary>
/// Records public form submissions and raises the ops alert that gets them
/// worked. The record and its alert are committed together, so an alert can
/// never point at a row that does not exist, and a stored lead can never be
/// left with nobody told about it.
/// </summary>
public sealed class LeadSubmissionService(
    AppDbContext db,
    ITurnstileVerifier turnstileVerifier,
    IOutboxNudge outboxNudge) : ILeadSubmissionService
{
    public async Task<LeadSubmissionOutcome> SubmitCustomTripRequestAsync(
        CustomTripRequestSubmission request,
        string? remoteIp,
        CancellationToken cancellationToken = default)
    {
        var verification = await VerifyAsync(
            request.TurnstileToken,
            TurnstileActions.CustomTripSubmit,
            remoteIp,
            cancellationToken);
        if (verification is { } failure)
        {
            return failure;
        }

        var record = new CustomTripRequest
        {
            Name = request.Name,
            Email = request.Email,
            Phone = request.Phone,
            Description = request.Description,
            DateFrom = request.DateFrom,
            DateTo = request.DateTo,
            Pax = request.Pax,
            BudgetTetri = request.BudgetTetri,
        };

        await SaveWithAlertAsync(
            record,
            saved => OutboxMessage.Create(
                OutboxMessageTypes.OpsCustomTripRequest,
                new { requestId = saved.Id }),
            cancellationToken);
        return LeadSubmissionOutcome.Submitted;
    }

    public async Task<LeadSubmissionOutcome> SubmitDriverApplicationAsync(
        DriverApplicationSubmission request,
        string? remoteIp,
        CancellationToken cancellationToken = default)
    {
        var verification = await VerifyAsync(
            request.TurnstileToken,
            TurnstileActions.DriverApplicationSubmit,
            remoteIp,
            cancellationToken);
        if (verification is { } failure)
        {
            return failure;
        }

        var record = new DriverApplication
        {
            Name = request.Name,
            Email = request.Email,
            Phone = request.Phone,
            City = request.City,
            VehicleDesc = request.VehicleDesc,
            Languages = request.Languages,
        };

        await SaveWithAlertAsync(
            record,
            saved => OutboxMessage.Create(
                OutboxMessageTypes.OpsDriverApplication,
                new { applicationId = saved.Id }),
            cancellationToken);
        return LeadSubmissionOutcome.Submitted;
    }

    /// <summary>Returns the failing outcome, or null when the token is good.</summary>
    private async Task<LeadSubmissionOutcome?> VerifyAsync(
        string token,
        string action,
        string? remoteIp,
        CancellationToken cancellationToken)
    {
        var verification = await turnstileVerifier.VerifyAsync(
            token,
            action,
            remoteIp,
            cancellationToken);
        return verification switch
        {
            TurnstileVerificationResult.Verified => null,
            TurnstileVerificationResult.Rejected => LeadSubmissionOutcome.VerificationRejected,
            _ => LeadSubmissionOutcome.VerificationUnavailable,
        };
    }

    /// <summary>
    /// Writes the record, then its alert, in one transaction. The alert payload
    /// carries the row id, which the database only assigns on the first save.
    /// </summary>
    private async Task SaveWithAlertAsync<TRecord>(
        TRecord record,
        Func<TRecord, OutboxMessage> buildAlert,
        CancellationToken cancellationToken)
        where TRecord : class
    {
        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
        db.Add(record);
        await db.SaveChangesAsync(cancellationToken);
        db.OutboxMessages.Add(buildAlert(record));
        await db.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        outboxNudge.Nudge();
    }
}
