using Api.Domain;
using Api.Infrastructure;
using Api.Infrastructure.Outbox;

namespace Api.Modules.Booking;

public enum BookingSubmissionOutcome
{
    Submitted,
    QuoteUnavailable,
    NoEligibleDrivers,
    VerificationRejected,
    VerificationUnavailable,
}

public sealed record BookingSubmissionResult(
    BookingSubmissionOutcome Outcome,
    Api.Domain.Booking? Booking = null,
    int OfferCount = 0,
    BookingQuoteResult? QuoteResult = null);

public interface IBookingSubmissionService
{
    Task<BookingSubmissionResult> SubmitAsync(
        BookingSubmitRequest request,
        string? remoteIp,
        CancellationToken cancellationToken = default);
}

public sealed class BookingSubmissionService(
    AppDbContext db,
    IBookingQuoteService quoteService,
    IBookingDispatchService dispatchService,
    IBookingStateMachine stateMachine,
    ITurnstileVerifier turnstileVerifier,
    IOutboxNudge outboxNudge) : IBookingSubmissionService
{
    public async Task<BookingSubmissionResult> SubmitAsync(
        BookingSubmitRequest request,
        string? remoteIp,
        CancellationToken cancellationToken = default)
    {
        var quoteResult = await quoteService.QuoteAsync(
            request.RouteSlug,
            request.VehicleClassCode,
            request.Pax,
            request.AddOnCodes,
            cancellationToken);
        if (quoteResult.Quote is not { } quote)
        {
            return new BookingSubmissionResult(
                BookingSubmissionOutcome.QuoteUnavailable,
                QuoteResult: quoteResult);
        }

        var dispatchMode = BookingRequestValues.ParseDispatchMode(request.DispatchMode);
        var hasAvailability = await dispatchService.HasEligibleDriverAsync(
            quote.VehicleClassId,
            request.TravelDate,
            dispatchMode,
            request.DirectDriverId,
            cancellationToken);
        if (!hasAvailability)
        {
            return new BookingSubmissionResult(BookingSubmissionOutcome.NoEligibleDrivers);
        }

        var verification = await turnstileVerifier.VerifyAsync(
            request.TurnstileToken,
            remoteIp,
            cancellationToken);
        if (verification != TurnstileVerificationResult.Verified)
        {
            return new BookingSubmissionResult(
                verification == TurnstileVerificationResult.Rejected
                    ? BookingSubmissionOutcome.VerificationRejected
                    : BookingSubmissionOutcome.VerificationUnavailable);
        }

        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
        var booking = new Api.Domain.Booking
        {
            RouteProductId = quote.RouteProductId,
            TravelDate = request.TravelDate,
            PickupTime = request.PickupTime,
            PickupText = request.PickupText,
            DropoffText = request.DropoffText,
            VehicleClassId = quote.VehicleClassId,
            Pax = request.Pax,
            FlightNumber = request.FlightNumber,
            Notes = request.Notes,
            ContactName = request.ContactName,
            ContactEmail = request.ContactEmail,
            ContactPhone = request.ContactPhone,
            Locale = request.Locale,
            Status = BookingStatus.PendingConfirmation,
            Source = BookingSource.Web,
            PaymentMethod = PaymentMethod.Online,
            DispatchMode = dispatchMode,
            PriceSnapshotJson = quote.PriceSnapshotJson,
            TotalTetri = quote.TotalTetri,
            AddOns = quote.AddOns.Select(addOn => new BookingAddOn
            {
                AddOnId = addOn.AddOnId,
                PriceTetri = addOn.Price.PriceTetri,
            }).ToList(),
        };

        await stateMachine.CreateAsync(booking, BookingActor.Traveler, ct: cancellationToken);
        var dispatch = await dispatchService.DispatchAsync(
            booking.Id,
            request.DirectDriverId,
            cancellationToken);
        if (dispatch.Outcome == BookingDispatchOutcome.NoEligibleDrivers)
        {
            await transaction.RollbackAsync(cancellationToken);
            return new BookingSubmissionResult(BookingSubmissionOutcome.NoEligibleDrivers);
        }

        if (dispatch.Outcome != BookingDispatchOutcome.Dispatched)
        {
            throw new InvalidOperationException(
                $"New booking {booking.Id} could not be dispatched: {dispatch.Outcome}.");
        }

        await transaction.CommitAsync(cancellationToken);
        outboxNudge.Nudge();
        return new BookingSubmissionResult(
            BookingSubmissionOutcome.Submitted,
            booking,
            dispatch.OfferCount);
    }
}
