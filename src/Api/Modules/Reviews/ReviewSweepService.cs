using Api.Domain;
using Api.Infrastructure;
using Api.Infrastructure.Outbox;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace Api.Modules.Reviews;

public interface IReviewSweepService
{
    Task<int> SendInvitationsAsync(CancellationToken cancellationToken = default);
}

/// <summary>
/// Finds completed trips whose review invitation is due. The persisted marker
/// and row lock make overlapping recurring runs safe.
/// </summary>
public sealed class ReviewSweepService(
    AppDbContext db,
    IOutboxNudge outboxNudge,
    IOptions<ReviewOptions> options,
    TimeProvider timeProvider) : IReviewSweepService
{
    public async Task<int> SendInvitationsAsync(CancellationToken cancellationToken = default)
    {
        var now = timeProvider.GetUtcNow().UtcDateTime;
        var cutoff = now.AddHours(-options.Value.InvitationDelayHours);
        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);

        var bookings = await db.Bookings
            .FromSqlInterpolated($$"""
                SELECT * FROM "Bookings"
                WHERE "Status" = 'Completed'
                  AND "DriverId" IS NOT NULL
                  AND "PersonalDataErasedAtUtc" IS NULL
                  AND "StatusChangedAtUtc" <= {{cutoff}}
                  AND "ReviewEmailSentAtUtc" IS NULL
                ORDER BY "Id"
                LIMIT {{options.Value.SweepBatchSize}}
                FOR UPDATE SKIP LOCKED
                """)
            .ToListAsync(cancellationToken);

        foreach (var booking in bookings)
        {
            booking.ReviewEmailSentAtUtc = now;
            booking.UpdatedAtUtc = now;
            db.OutboxMessages.Add(OutboxMessage.Create(
                OutboxMessageTypes.EmailReviewInvitation,
                new { bookingId = booking.Id }));
        }

        if (bookings.Count == 0)
        {
            return 0;
        }

        await db.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        outboxNudge.Nudge();
        return bookings.Count;
    }
}
