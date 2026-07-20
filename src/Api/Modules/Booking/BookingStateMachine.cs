using Api.Domain;
using Api.Infrastructure;
using Api.Infrastructure.Outbox;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using Npgsql;
using BookingEntity = Api.Domain.Booking;

namespace Api.Modules.Booking;

public sealed class BookingStateMachine(
    AppDbContext db,
    IOptions<BookingOptions> options,
    BookingRefundCalculator refundCalculator,
    TimeProvider timeProvider,
    IOutboxNudge outboxNudge) : IBookingStateMachine
{
    public async Task<BookingEntity> CreateAsync(
        BookingEntity booking, BookingActor actor, string? note = null, CancellationToken ct = default)
    {
        if (!BookingTransitionMatrix.IsInitial(booking.Status))
        {
            throw new BookingTransitionException(null, booking.Status);
        }

        booking.SetPickup(booking.TravelDate, booking.PickupTime);
        // Whoever holds the money owes the other side: online money sits with
        // the platform, cash sits with the driver. Derived, never chosen.
        booking.CollectedBy = booking.PaymentMethod == PaymentMethod.Offline
            ? CollectedBy.Driver
            : CollectedBy.Platform;
        var now = DateTime.UtcNow;
        booking.StatusChangedAtUtc = now;
        booking.PublicCode = await NextPublicCodeAsync(ct);

        // The outbox row needs the generated booking id, so the insert happens
        // in two saves under one transaction. An already-open transaction is
        // joined instead, letting callers add dispatch offers atomically.
        var ownTransaction = db.Database.CurrentTransaction is null
            ? await db.Database.BeginTransactionAsync(ct)
            : null;
        try
        {
            db.Bookings.Add(booking);
            db.BookingStateTransitions.Add(new BookingStateTransition
            {
                Booking = booking,
                FromStatus = null,
                ToStatus = booking.Status,
                ActorType = actor.Type,
                ActorId = actor.Id,
                Note = note,
                AtUtc = now,
            });
            await db.SaveChangesAsync(ct);

            db.OutboxMessages.Add(OutboxMessage.Create(
                OutboxMessageTypes.EmailBookingReceived, new { bookingId = booking.Id }));
            await db.SaveChangesAsync(ct);

            if (ownTransaction is not null)
            {
                await ownTransaction.CommitAsync(ct);
                // The row is committed; a caller joining an outer transaction
                // owns the nudge instead, once its own commit lands.
                outboxNudge.Nudge();
            }
        }
        finally
        {
            if (ownTransaction is not null)
            {
                await ownTransaction.DisposeAsync();
            }
        }

        return booking;
    }

    public async Task<OfferActionResult> ConfirmOfferAsync(long offerId, CancellationToken ct = default)
    {
        try
        {
            return await ConfirmOfferCoreAsync(offerId, ct);
        }
        catch (Exception ex) when (IsDeadlock(ex))
        {
            // Confirmations racing across bookings of the same driver and date
            // can deadlock between the uniqueness check and the offer updates.
            // The database aborts one; re-reading fresh state answers it from
            // whatever the survivor committed.
            db.ChangeTracker.Clear();
            return await ConfirmOfferCoreAsync(offerId, ct);
        }
    }

    private async Task<OfferActionResult> ConfirmOfferCoreAsync(long offerId, CancellationToken ct)
    {
        await using var transaction = await db.Database.BeginTransactionAsync(ct);

        // The offer is read before the booking lock; every actionability
        // decision below happens only after the lock is held.
        var offer = await db.BookingDispatchOffers.SingleAsync(o => o.Id == offerId, ct);
        var booking = await LockBookingAsync(offer.BookingId, ct)
            ?? throw new InvalidOperationException($"Offer {offerId} references a missing booking.");

        if (await ConvertCrossDateSupersededOfferToConflictAsync(offer, booking, ct))
        {
            await db.SaveChangesAsync(ct);
            await transaction.CommitAsync(ct);
            outboxNudge.Nudge();
            return OfferActionResult.DateConflict;
        }

        if (offer.Status != DispatchOfferStatus.Pending || booking.Status != BookingStatus.PendingConfirmation)
        {
            return MapUnactionable(offer, booking);
        }

        var driver = await db.Drivers.SingleAsync(d => d.Id == offer.DriverId, ct);
        booking.DriverId = offer.DriverId;
        booking.CommissionPct = driver.CommissionPctOverride ?? options.Value.CommissionDefaultPct;
        ApplyTransition(booking, BookingStatus.Confirmed, BookingActor.ForDriver(offer.DriverId), note: null);

        // The booking row alone is saved first: this is where the one-confirmed-
        // booking-per-driver-per-date index and availability trigger accept or
        // reject the confirmation. No offer rows are locked while the database
        // resolves that schedule decision.
        try
        {
            await db.SaveChangesAsync(ct);
        }
        catch (DbUpdateException ex) when (IsDateConflict(ex))
        {
            await transaction.RollbackAsync(ct);
            db.ChangeTracker.Clear();
            return await RecordDateConflictAsync(offerId, ct);
        }
        catch (DbUpdateException ex) when (IsAvailabilityConflict(ex))
        {
            await transaction.RollbackAsync(ct);
            db.ChangeTracker.Clear();
            return await RecordAvailabilityConflictAsync(offerId, ct);
        }

        var now = DateTime.UtcNow;
        offer.Status = DispatchOfferStatus.Confirmed;
        offer.RespondedAtUtc = now;
        QueueOfferCardUpdate(offer.Id);

        // First confirmation wins: the other open offers on this booking lose.
        var losers = await db.BookingDispatchOffers
            .Where(o => o.BookingId == booking.Id && o.Id != offer.Id && o.Status == DispatchOfferStatus.Pending)
            .ToListAsync(ct);
        foreach (var loser in losers)
        {
            loser.Status = DispatchOfferStatus.Superseded;
            QueueOfferCardUpdate(loser.Id);
        }

        db.OutboxMessages.Add(OutboxMessage.Create(
            OutboxMessageTypes.EmailBookingConfirmed, new { bookingId = booking.Id }));
        if (booking.PaymentMethod == PaymentMethod.Online)
        {
            db.OutboxMessages.Add(OutboxMessage.Create(
                OutboxMessageTypes.PaymentCapture, new { bookingId = booking.Id }));
        }

        await SupersedeCrossDateOffersAsync(booking, offer.DriverId, ct);

        await db.SaveChangesAsync(ct);
        await transaction.CommitAsync(ct);
        outboxNudge.Nudge();
        return OfferActionResult.Confirmed;
    }

    /// <summary>
    /// The confirmation lost to a same-date booking this driver already holds.
    /// The rejection is folded into offer semantics: this offer is declined
    /// with a date-conflict reason, and the booking closes the same way it
    /// would after any other decline.
    /// </summary>
    private async Task<OfferActionResult> RecordDateConflictAsync(long offerId, CancellationToken ct)
        => await RecordConfirmationConflictAsync(
            offerId,
            OfferDeclineReasons.DateConflict,
            OfferActionResult.DateConflict,
            ct);

    private async Task<OfferActionResult> RecordAvailabilityConflictAsync(
        long offerId,
        CancellationToken ct)
        => await RecordConfirmationConflictAsync(
            offerId,
            OfferDeclineReasons.AvailabilityConflict,
            OfferActionResult.DateUnavailable,
            ct);

    private async Task<OfferActionResult> RecordConfirmationConflictAsync(
        long offerId,
        string declineReason,
        OfferActionResult result,
        CancellationToken ct)
    {
        await using var transaction = await db.Database.BeginTransactionAsync(ct);

        var offer = await db.BookingDispatchOffers.SingleAsync(o => o.Id == offerId, ct);
        var booking = await LockBookingAsync(offer.BookingId, ct)
            ?? throw new InvalidOperationException($"Offer {offerId} references a missing booking.");

        if (await ConvertCrossDateSupersededOfferToConflictAsync(offer, booking, ct))
        {
            await db.SaveChangesAsync(ct);
            await transaction.CommitAsync(ct);
            outboxNudge.Nudge();
            return OfferActionResult.DateConflict;
        }

        // The winning confirmation may have withdrawn this offer while the
        // conflict was being detected; whatever it left behind is the answer.
        if (offer.Status != DispatchOfferStatus.Pending || booking.Status != BookingStatus.PendingConfirmation)
        {
            return MapUnactionable(offer, booking);
        }

        offer.Status = DispatchOfferStatus.Declined;
        offer.DeclineReason = declineReason;
        offer.RespondedAtUtc = DateTime.UtcNow;
        QueueOfferCardUpdate(offer.Id);
        await CloseBookingAfterDeclineAsync(booking, offer, ct);

        await db.SaveChangesAsync(ct);
        await transaction.CommitAsync(ct);
        outboxNudge.Nudge();
        return result;
    }

    /// <summary>
    /// A same-date win withdraws this driver's other open cards immediately.
    /// If the driver was already confirming one of those cards, fold that
    /// response into the date-conflict semantics instead of reporting that a
    /// different driver took the unrelated booking.
    /// </summary>
    private async Task<bool> ConvertCrossDateSupersededOfferToConflictAsync(
        BookingDispatchOffer offer,
        BookingEntity booking,
        CancellationToken ct)
    {
        if (offer.Status != DispatchOfferStatus.Superseded
            || booking.Status != BookingStatus.PendingConfirmation
            || !await db.Bookings.AnyAsync(other =>
                other.Id != booking.Id
                && other.DriverId == offer.DriverId
                && other.TravelDate == booking.TravelDate
                && other.Status == BookingStatus.Confirmed,
                ct))
        {
            return false;
        }

        offer.Status = DispatchOfferStatus.Declined;
        offer.DeclineReason = OfferDeclineReasons.DateConflict;
        offer.RespondedAtUtc = DateTime.UtcNow;
        QueueOfferCardUpdate(offer.Id);
        await CloseBookingAfterDeclineAsync(booking, offer, ct);
        return true;
    }

    public async Task<OfferActionResult> DeclineOfferAsync(
        long offerId, string? reason = null, CancellationToken ct = default)
    {
        await using var transaction = await db.Database.BeginTransactionAsync(ct);

        var offer = await db.BookingDispatchOffers.SingleAsync(o => o.Id == offerId, ct);
        var booking = await LockBookingAsync(offer.BookingId, ct)
            ?? throw new InvalidOperationException($"Offer {offerId} references a missing booking.");

        if (offer.Status != DispatchOfferStatus.Pending || booking.Status != BookingStatus.PendingConfirmation)
        {
            return MapUnactionable(offer, booking);
        }

        offer.Status = DispatchOfferStatus.Declined;
        offer.DeclineReason = reason;
        offer.RespondedAtUtc = DateTime.UtcNow;
        QueueOfferCardUpdate(offer.Id);
        await CloseBookingAfterDeclineAsync(booking, offer, ct);

        await db.SaveChangesAsync(ct);
        await transaction.CommitAsync(ct);
        outboxNudge.Nudge();
        return OfferActionResult.Declined;
    }

    public async Task<TravelerCancellationResult> CancelByTravelerAsync(
        long bookingId,
        BookingActor actor,
        string? note = null,
        int? refundOverrideTetri = null,
        CancellationToken ct = default)
    {
        await using var transaction = await db.Database.BeginTransactionAsync(ct);

        var booking = await LockBookingAsync(bookingId, ct);
        if (booking is null)
        {
            return new TravelerCancellationResult(BookingCancelOutcome.NotAllowed);
        }

        if (booking.Status == BookingStatus.CancelledByTraveler)
        {
            var transition = await db.BookingStateTransitions
                .AsNoTracking()
                .Where(row => row.BookingId == booking.Id
                    && row.ToStatus == BookingStatus.CancelledByTraveler)
                .OrderByDescending(row => row.Id)
                .Select(row => new { row.FromStatus, row.RefundTetri, row.AtUtc })
                .FirstOrDefaultAsync(ct)
                ?? throw new InvalidOperationException(
                    $"Cancelled booking {booking.Id} has no cancellation transition.");
            if (transition.FromStatus is not { } fromStatus)
            {
                throw new InvalidOperationException(
                    $"Cancelled booking {booking.Id} has no source status.");
            }

            var originalRefundTetri = transition.RefundTetri ?? refundCalculator.Calculate(
                booking.TotalTetri,
                fromStatus,
                booking.PickupAtUtc,
                transition.AtUtc,
                BookingCancellationCause.Traveler);
            return new TravelerCancellationResult(
                BookingCancelOutcome.AlreadyCancelled,
                originalRefundTetri);
        }

        if (!BookingTransitionMatrix.IsLegal(booking.Status, BookingStatus.CancelledByTraveler))
        {
            return new TravelerCancellationResult(BookingCancelOutcome.NotAllowed);
        }

        if (refundOverrideTetri is not null
            && (actor.Type != BookingActorType.Admin
                || refundOverrideTetri < 0
                || refundOverrideTetri > booking.TotalTetri))
        {
            throw new ArgumentOutOfRangeException(
                nameof(refundOverrideTetri),
                "Only an admin may override a refund, within the booking total.");
        }

        var statusBeforeCancellation = booking.Status;
        // PostgreSQL timestamps have microsecond precision. Normalize before
        // both calculation and persistence so a replay at an exact policy
        // boundary receives the same tier from the stored transition instant.
        var currentUtc = timeProvider.GetUtcNow().UtcDateTime;
        var cancelledAtUtc = new DateTime(
            currentUtc.Ticks - currentUtc.Ticks % TimeSpan.TicksPerMicrosecond,
            DateTimeKind.Utc);
        var refundTetri = refundOverrideTetri ?? refundCalculator.Calculate(
            booking.TotalTetri,
            statusBeforeCancellation,
            booking.PickupAtUtc,
            cancelledAtUtc,
            BookingCancellationCause.Traveler);
        var wasAwaitingConfirmation = statusBeforeCancellation == BookingStatus.PendingConfirmation;
        ApplyTransition(
            booking,
            BookingStatus.CancelledByTraveler,
            actor,
            note,
            cancelledAtUtc,
            refundTetri);
        if (wasAwaitingConfirmation)
        {
            await CloseOpenOffersAsync(booking.Id, ct);
        }

        db.OutboxMessages.Add(OutboxMessage.Create(
            OutboxMessageTypes.EmailBookingCancelledByTraveler, new { bookingId = booking.Id }));
        db.OutboxMessages.Add(OutboxMessage.Create(
            OutboxMessageTypes.OpsAlert,
            new { kind = OpsAlertKinds.BookingCancelledByTraveler, bookingId = booking.Id }));
        if (refundTetri > 0)
        {
            QueueAutomaticRefund(booking);
        }

        await db.SaveChangesAsync(ct);
        await transaction.CommitAsync(ct);
        outboxNudge.Nudge();
        return new TravelerCancellationResult(BookingCancelOutcome.Cancelled, refundTetri);
    }

    public async Task<BookingCancelOutcome> CancelByDriverAsync(
        long bookingId, BookingActor actor, string? note = null, CancellationToken ct = default)
    {
        await using var transaction = await db.Database.BeginTransactionAsync(ct);

        var booking = await LockBookingAsync(bookingId, ct);
        if (booking is null)
        {
            return BookingCancelOutcome.NotAllowed;
        }

        if (booking.Status == BookingStatus.CancelledByDriver)
        {
            return BookingCancelOutcome.AlreadyCancelled;
        }

        if (!BookingTransitionMatrix.IsLegal(booking.Status, BookingStatus.CancelledByDriver))
        {
            return BookingCancelOutcome.NotAllowed;
        }

        ApplyTransition(
            booking,
            BookingStatus.CancelledByDriver,
            actor,
            note,
            refundTetri: booking.TotalTetri);

        db.OutboxMessages.Add(OutboxMessage.Create(
            OutboxMessageTypes.EmailBookingCancelledByDriver, new { bookingId = booking.Id }));
        db.OutboxMessages.Add(OutboxMessage.Create(
            OutboxMessageTypes.OpsAlert,
            new { kind = OpsAlertKinds.BookingCancelledByDriver, bookingId = booking.Id }));
        QueueAutomaticRefund(booking);

        await db.SaveChangesAsync(ct);
        await transaction.CommitAsync(ct);
        outboxNudge.Nudge();
        return BookingCancelOutcome.Cancelled;
    }

    public async Task<bool> ExpireAsync(long bookingId, CancellationToken ct = default)
    {
        await using var transaction = await db.Database.BeginTransactionAsync(ct);

        var booking = await LockBookingAsync(bookingId, ct);
        if (booking is null || booking.Status != BookingStatus.PendingConfirmation)
        {
            return false;
        }

        ApplyTransition(booking, BookingStatus.Expired, BookingActor.System, note: null);
        await CloseOpenOffersAsync(booking.Id, ct);

        db.OutboxMessages.Add(OutboxMessage.Create(
            OutboxMessageTypes.EmailBookingExpired, new { bookingId = booking.Id }));
        db.OutboxMessages.Add(OutboxMessage.Create(
            OutboxMessageTypes.OpsAlert,
            new { kind = OpsAlertKinds.BookingExpired, bookingId = booking.Id }));
        QueueAutomaticRefund(booking);

        await db.SaveChangesAsync(ct);
        await transaction.CommitAsync(ct);
        outboxNudge.Nudge();
        return true;
    }

    public async Task<bool> CompleteAsync(long bookingId, BookingActor actor, CancellationToken ct = default)
    {
        await using var transaction = await db.Database.BeginTransactionAsync(ct);

        var booking = await LockBookingAsync(bookingId, ct);
        if (booking is null || booking.Status != BookingStatus.Confirmed)
        {
            return false;
        }

        ApplyTransition(booking, BookingStatus.Completed, actor, note: null);

        await db.SaveChangesAsync(ct);
        await transaction.CommitAsync(ct);
        return true;
    }

    public async Task<bool> AbandonAsync(long bookingId, CancellationToken ct = default)
    {
        await using var transaction = await db.Database.BeginTransactionAsync(ct);

        var booking = await LockBookingAsync(bookingId, ct);
        if (booking is null || booking.Status != BookingStatus.PendingPayment)
        {
            return false;
        }

        ApplyTransition(booking, BookingStatus.Abandoned, BookingActor.System, note: null);

        await db.SaveChangesAsync(ct);
        await transaction.CommitAsync(ct);
        return true;
    }

    public async Task<bool> MarkPaymentSecuredAsync(
        long bookingId, string? note = null, CancellationToken ct = default)
    {
        var ownTransaction = db.Database.CurrentTransaction is null
            ? await db.Database.BeginTransactionAsync(ct)
            : null;
        try
        {
            var booking = await LockBookingAsync(bookingId, ct);
            if (booking is null || booking.Status != BookingStatus.PendingPayment)
            {
                return false;
            }

            ApplyTransition(booking, BookingStatus.PendingConfirmation, BookingActor.System, note);

            await db.SaveChangesAsync(ct);
            if (ownTransaction is not null)
            {
                await ownTransaction.CommitAsync(ct);
                outboxNudge.Nudge();
            }

            return true;
        }
        finally
        {
            if (ownTransaction is not null)
            {
                await ownTransaction.DisposeAsync();
            }
        }
    }

    public async Task<ReassignOutcome> ReassignAsync(
        long bookingId, long newDriverId, BookingActor actor, CancellationToken ct = default)
    {
        await using var transaction = await db.Database.BeginTransactionAsync(ct);

        var booking = await LockBookingAsync(bookingId, ct);
        if (booking is null)
        {
            return ReassignOutcome.NotFound;
        }

        if (booking.Status != BookingStatus.Confirmed)
        {
            return ReassignOutcome.NotConfirmed;
        }

        if (booking.DriverId == newDriverId)
        {
            return ReassignOutcome.SameDriver;
        }

        var incomingDriver = await db.Drivers.SingleOrDefaultAsync(d => d.Id == newDriverId, ct);
        if (incomingDriver is null || incomingDriver.Status != DriverStatus.Active)
        {
            return ReassignOutcome.DriverNotEligible;
        }

        var outgoingDriverId = booking.DriverId!.Value;
        booking.DriverId = newDriverId;
        // The incoming driver earns under their own terms, so the frozen rate
        // is taken again for them.
        booking.CommissionPct = incomingDriver.CommissionPctOverride ?? options.Value.CommissionDefaultPct;
        ApplyTransition(booking, BookingStatus.Confirmed, actor,
            $"reassign: driver {outgoingDriverId} → {newDriverId}");

        // Saved alone first so the same-date uniqueness check answers before
        // any offer rows are touched.
        try
        {
            await db.SaveChangesAsync(ct);
        }
        catch (DbUpdateException ex) when (IsDateConflict(ex))
        {
            await transaction.RollbackAsync(ct);
            db.ChangeTracker.Clear();
            return ReassignOutcome.DateConflict;
        }
        catch (DbUpdateException ex) when (IsAvailabilityConflict(ex))
        {
            await transaction.RollbackAsync(ct);
            db.ChangeTracker.Clear();
            return ReassignOutcome.DateUnavailable;
        }

        var now = DateTime.UtcNow;
        var outgoingOffer = await db.BookingDispatchOffers.SingleOrDefaultAsync(
            o => o.BookingId == booking.Id && o.DriverId == outgoingDriverId
                && o.Status == DispatchOfferStatus.Confirmed,
            ct);
        if (outgoingOffer is not null)
        {
            outgoingOffer.Status = DispatchOfferStatus.Superseded;
            QueueOfferCardUpdate(outgoingOffer.Id);
        }

        // The incoming driver may already have an offer row from an earlier
        // broadcast round; one row per driver per booking, so it is repurposed.
        var incomingOffer = await db.BookingDispatchOffers.SingleOrDefaultAsync(
            o => o.BookingId == booking.Id && o.DriverId == newDriverId, ct);
        if (incomingOffer is null)
        {
            db.BookingDispatchOffers.Add(new BookingDispatchOffer
            {
                BookingId = booking.Id,
                DriverId = newDriverId,
                Status = DispatchOfferStatus.Confirmed,
                Note = OfferNotes.AdminReassign,
                SentAtUtc = now,
                RespondedAtUtc = now,
            });
        }
        else
        {
            incomingOffer.Status = DispatchOfferStatus.Confirmed;
            incomingOffer.Note = OfferNotes.AdminReassign;
            incomingOffer.RespondedAtUtc = now;
            QueueOfferCardUpdate(incomingOffer.Id);
        }

        await SupersedeCrossDateOffersAsync(booking, newDriverId, ct);

        db.OutboxMessages.Add(OutboxMessage.Create(
            OutboxMessageTypes.EmailDriverDetailsUpdated, new { bookingId = booking.Id }));

        await db.SaveChangesAsync(ct);
        await transaction.CommitAsync(ct);
        outboxNudge.Nudge();
        return ReassignOutcome.Reassigned;
    }

    /// <summary>
    /// Records the status change and its history row. Every mutation of
    /// booking status in the codebase funnels through here, inside a
    /// transaction that holds the booking's row lock.
    /// </summary>
    private void ApplyTransition(
        BookingEntity booking,
        BookingStatus to,
        BookingActor actor,
        string? note,
        DateTime? atUtc = null,
        int? refundTetri = null)
    {
        if (!BookingTransitionMatrix.IsLegal(booking.Status, to))
        {
            throw new BookingTransitionException(booking.Status, to);
        }

        var now = atUtc ?? DateTime.UtcNow;
        db.BookingStateTransitions.Add(new BookingStateTransition
        {
            BookingId = booking.Id,
            FromStatus = booking.Status,
            ToStatus = to,
            ActorType = actor.Type,
            ActorId = actor.Id,
            Note = note,
            RefundTetri = refundTetri,
            AtUtc = now,
        });
        booking.Status = to;
        booking.StatusChangedAtUtc = now;
        booking.UpdatedAtUtc = now;
    }

    /// <summary>
    /// After a decline is recorded on the offer: direct dispatch had exactly
    /// one driver, so the booking is declined; a broadcast booking survives
    /// until no open offers remain, then expires early rather than keeping the
    /// traveler waiting for a window nobody can fill.
    /// </summary>
    private async Task CloseBookingAfterDeclineAsync(
        BookingEntity booking, BookingDispatchOffer offer, CancellationToken ct)
    {
        if (booking.DispatchMode == DispatchMode.Direct)
        {
            ApplyTransition(booking, BookingStatus.Declined,
                BookingActor.ForDriver(offer.DriverId), offer.DeclineReason);
            db.OutboxMessages.Add(OutboxMessage.Create(
                OutboxMessageTypes.EmailBookingDeclined, new { bookingId = booking.Id }));
            db.OutboxMessages.Add(OutboxMessage.Create(
                OutboxMessageTypes.OpsAlert,
                new
                {
                    kind = OpsAlertKinds.BookingDeclined,
                    bookingId = booking.Id,
                    offerId = offer.Id,
                }));
            QueueAutomaticRefund(booking);
            return;
        }

        var openOffersRemain = await db.BookingDispatchOffers.AnyAsync(
            o => o.BookingId == booking.Id && o.Id != offer.Id && o.Status == DispatchOfferStatus.Pending, ct);
        if (openOffersRemain)
        {
            return;
        }

        ApplyTransition(booking, BookingStatus.Expired, BookingActor.System, BookingTransitionNotes.AllDeclined);
        db.OutboxMessages.Add(OutboxMessage.Create(
            OutboxMessageTypes.EmailBookingExpired, new { bookingId = booking.Id }));
        db.OutboxMessages.Add(OutboxMessage.Create(
            OutboxMessageTypes.OpsAlert,
            new
            {
                kind = OpsAlertKinds.BookingExpired,
                bookingId = booking.Id,
                offerId = offer.Id,
            }));
        QueueAutomaticRefund(booking);
    }

    private void QueueAutomaticRefund(BookingEntity booking)
    {
        if (booking.PaymentMethod != PaymentMethod.Online)
        {
            return;
        }

        db.OutboxMessages.Add(OutboxMessage.Create(
            OutboxMessageTypes.PaymentInitiateRefund,
            new { bookingId = booking.Id }));
    }

    /// <summary>
    /// A driver who just won a booking cannot serve another one the same day,
    /// so their open offers on other bookings of that date are withdrawn and
    /// ops is alerted to the shrunken candidate pool.
    /// </summary>
    private async Task SupersedeCrossDateOffersAsync(
        BookingEntity booking, long driverId, CancellationToken ct)
    {
        var crossDateOffers = await db.BookingDispatchOffers
            .Where(o => o.DriverId == driverId
                && o.BookingId != booking.Id
                && o.Status == DispatchOfferStatus.Pending
                && o.Booking.TravelDate == booking.TravelDate)
            .ToListAsync(ct);
        foreach (var other in crossDateOffers)
        {
            other.Status = DispatchOfferStatus.Superseded;
            QueueOfferCardUpdate(other.Id);
            db.OutboxMessages.Add(OutboxMessage.Create(
                OutboxMessageTypes.OpsAlert,
                new
                {
                    kind = OpsAlertKinds.CrossDateOffersSuperseded,
                    bookingId = other.BookingId,
                    offerId = other.Id,
                }));
        }
    }

    /// <summary>Open offers die with the booking's confirmation window.</summary>
    private async Task CloseOpenOffersAsync(long bookingId, CancellationToken ct)
    {
        var openOffers = await db.BookingDispatchOffers
            .Where(o => o.BookingId == bookingId && o.Status == DispatchOfferStatus.Pending)
            .ToListAsync(ct);
        foreach (var offer in openOffers)
        {
            offer.Status = DispatchOfferStatus.Expired;
            QueueOfferCardUpdate(offer.Id);
        }
    }

    private void QueueOfferCardUpdate(long offerId) => db.OutboxMessages.Add(
        OutboxMessage.Create(OutboxMessageTypes.TelegramOfferStatusChanged, new { offerId }));

    /// <summary>
    /// Answers a response that can no longer act from the state it finds, so
    /// duplicated and late callbacks always resolve without a state change.
    /// </summary>
    private static OfferActionResult MapUnactionable(BookingDispatchOffer offer, BookingEntity booking) =>
        offer.Status switch
        {
            DispatchOfferStatus.Confirmed or DispatchOfferStatus.Declined => OfferActionResult.AlreadyResponded,
            DispatchOfferStatus.Superseded => OfferActionResult.AlreadyTaken,
            DispatchOfferStatus.Expired or DispatchOfferStatus.SendFailed => OfferActionResult.AlreadyClosed,
            // The offer is still open but the booking has moved on; the sweep
            // or a concurrent transition will close the offer shortly.
            _ => booking.Status == BookingStatus.Confirmed
                ? OfferActionResult.AlreadyTaken
                : OfferActionResult.AlreadyClosed,
        };

    /// <summary>
    /// Locks the booking row for the rest of the transaction and returns its
    /// current committed state. Concurrent transitions on one booking
    /// serialize here, which is what makes the re-check after this call
    /// authoritative.
    /// </summary>
    private async Task<BookingEntity?> LockBookingAsync(long bookingId, CancellationToken ct)
    {
        var rows = await db.Bookings
            .FromSqlRaw("""SELECT * FROM "Bookings" WHERE "Id" = {0} FOR UPDATE""", bookingId)
            .ToListAsync(ct);
        return rows.SingleOrDefault();
    }

    private async Task<string> NextPublicCodeAsync(CancellationToken ct)
    {
        var number = await db.Database
            .SqlQueryRaw<long>($"""SELECT nextval('{BookingDatabase.PublicCodeSequence}') AS "Value" """)
            .SingleAsync(ct);
        return $"GT-{TbilisiTime.CurrentYear}-{number:D6}";
    }

    private static bool IsDateConflict(DbUpdateException exception) =>
        exception.InnerException is PostgresException
        {
            SqlState: PostgresErrorCodes.UniqueViolation,
            ConstraintName: BookingDatabase.OneConfirmedPerDriverDateIndex,
        };

    private static bool IsAvailabilityConflict(DbUpdateException exception) =>
        exception.IsCheckViolation(DriverConsoleDatabase.AvailabilityConflictConstraint);

    private static bool IsDeadlock(Exception exception) =>
        exception is PostgresException { SqlState: PostgresErrorCodes.DeadlockDetected }
        || exception.InnerException is PostgresException { SqlState: PostgresErrorCodes.DeadlockDetected };
}
