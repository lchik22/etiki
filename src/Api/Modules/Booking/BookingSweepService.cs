using Api.Domain;
using Api.Infrastructure;
using Api.Infrastructure.Outbox;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace Api.Modules.Booking;

public sealed class BookingSweepService(
    AppDbContext db,
    IBookingStateMachine stateMachine,
    IOutboxNudge outboxNudge,
    IOptions<BookingOptions> options,
    TimeProvider timeProvider) : IBookingSweepService
{
    public async Task<int> SendDispatchRemindersAsync(CancellationToken cancellationToken = default)
    {
        var now = timeProvider.GetUtcNow().UtcDateTime;
        var cutoff = now.AddMinutes(-options.Value.DispatchReminderMinutes);
        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);

        // Row locks plus the marker update in the same transaction make this
        // safe when two workers overlap without creating one job per offer.
        var offers = await db.BookingDispatchOffers
            .FromSqlInterpolated($$"""
                SELECT * FROM "BookingDispatchOffers"
                WHERE "Status" = 'Pending'
                  AND "TelegramMessageId" IS NOT NULL
                  AND "SentAtUtc" <= {{cutoff}}
                  AND "RemindedAtUtc" IS NULL
                ORDER BY "Id"
                LIMIT {{options.Value.SweepBatchSize}}
                FOR UPDATE SKIP LOCKED
                """)
            .ToListAsync(cancellationToken);

        foreach (var offer in offers)
        {
            offer.RemindedAtUtc = now;
            db.OutboxMessages.Add(OutboxMessage.Create(
                OutboxMessageTypes.TelegramDispatchReminder, new { offerId = offer.Id }));
        }

        await CommitMarkedWorkAsync(offers.Count, transaction, cancellationToken);
        return offers.Count;
    }

    public async Task<int> EscalatePendingConfirmationsAsync(CancellationToken cancellationToken = default)
    {
        var now = timeProvider.GetUtcNow().UtcDateTime;
        var cutoff = now.AddMinutes(-options.Value.ConfirmationEscalationMinutes);
        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);

        var bookings = await db.Bookings
            .FromSqlInterpolated($$"""
                SELECT * FROM "Bookings"
                WHERE "Status" = 'PendingConfirmation'
                  AND "StatusChangedAtUtc" <= {{cutoff}}
                  AND "EscalatedAtUtc" IS NULL
                ORDER BY "Id"
                LIMIT {{options.Value.SweepBatchSize}}
                FOR UPDATE SKIP LOCKED
                """)
            .ToListAsync(cancellationToken);

        foreach (var booking in bookings)
        {
            booking.EscalatedAtUtc = now;
            booking.UpdatedAtUtc = now;
            db.OutboxMessages.Add(OutboxMessage.Create(
                OutboxMessageTypes.OpsAlert,
                new { kind = OpsAlertKinds.BookingConfirmationEscalated, bookingId = booking.Id }));
        }

        await CommitMarkedWorkAsync(bookings.Count, transaction, cancellationToken);
        return bookings.Count;
    }

    public async Task<int> ExpirePendingConfirmationsAsync(CancellationToken cancellationToken = default)
    {
        var cutoff = timeProvider.GetUtcNow().UtcDateTime
            .AddMinutes(-options.Value.ConfirmationExpiryMinutes);
        var bookingIds = await db.Bookings
            .AsNoTracking()
            .Where(booking => booking.Status == BookingStatus.PendingConfirmation
                && booking.StatusChangedAtUtc <= cutoff)
            .OrderBy(booking => booking.Id)
            .Select(booking => booking.Id)
            .Take(options.Value.SweepBatchSize)
            .ToListAsync(cancellationToken);

        var expired = 0;
        foreach (var bookingId in bookingIds)
        {
            if (await stateMachine.ExpireAsync(bookingId, cancellationToken))
            {
                expired++;
            }
        }

        return expired;
    }

    public async Task<int> AbandonPendingPaymentsAsync(CancellationToken cancellationToken = default)
    {
        var cutoff = timeProvider.GetUtcNow().UtcDateTime
            .AddMinutes(-options.Value.PaymentAbandonMinutes);
        var bookingIds = await db.Bookings
            .AsNoTracking()
            .Where(booking => booking.Status == BookingStatus.PendingPayment
                && booking.StatusChangedAtUtc <= cutoff)
            .OrderBy(booking => booking.Id)
            .Select(booking => booking.Id)
            .Take(options.Value.SweepBatchSize)
            .ToListAsync(cancellationToken);

        var abandoned = 0;
        foreach (var bookingId in bookingIds)
        {
            if (await stateMachine.AbandonAsync(bookingId, cancellationToken))
            {
                abandoned++;
            }
        }

        return abandoned;
    }

    public async Task<int> SendTripRemindersAsync(CancellationToken cancellationToken = default)
    {
        var now = timeProvider.GetUtcNow().UtcDateTime;
        var cutoff = now.AddHours(options.Value.TripReminderHours);
        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);

        var bookings = await db.Bookings
            .FromSqlInterpolated($$"""
                SELECT * FROM "Bookings"
                WHERE "Status" = 'Confirmed'
                  AND "PickupAtUtc" <= {{cutoff}}
                  AND "T24ReminderSentAtUtc" IS NULL
                ORDER BY "Id"
                LIMIT {{options.Value.SweepBatchSize}}
                FOR UPDATE SKIP LOCKED
                """)
            .ToListAsync(cancellationToken);

        foreach (var booking in bookings)
        {
            booking.T24ReminderSentAtUtc = now;
            booking.UpdatedAtUtc = now;
            db.OutboxMessages.Add(OutboxMessage.Create(
                OutboxMessageTypes.EmailTripReminder, new { bookingId = booking.Id }));
            db.OutboxMessages.Add(OutboxMessage.Create(
                OutboxMessageTypes.TelegramTripReminder, new { bookingId = booking.Id }));
        }

        await CommitMarkedWorkAsync(bookings.Count, transaction, cancellationToken);
        return bookings.Count;
    }

    public async Task<int> CompleteTripsAsync(CancellationToken cancellationToken = default)
    {
        var cutoff = timeProvider.GetUtcNow().UtcDateTime
            .AddHours(-options.Value.AutoCompleteDelayHours);
        var bookingIds = await db.Bookings
            .AsNoTracking()
            .Where(booking => booking.Status == BookingStatus.Confirmed
                && booking.PickupAtUtc <= cutoff)
            .OrderBy(booking => booking.Id)
            .Select(booking => booking.Id)
            .Take(options.Value.SweepBatchSize)
            .ToListAsync(cancellationToken);

        var completed = 0;
        foreach (var bookingId in bookingIds)
        {
            if (await stateMachine.CompleteAsync(bookingId, BookingActor.System, cancellationToken))
            {
                completed++;
            }
        }

        return completed;
    }

    private async Task CommitMarkedWorkAsync(
        int count,
        Microsoft.EntityFrameworkCore.Storage.IDbContextTransaction transaction,
        CancellationToken cancellationToken)
    {
        if (count == 0)
        {
            return;
        }

        await db.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        outboxNudge.Nudge();
    }
}
