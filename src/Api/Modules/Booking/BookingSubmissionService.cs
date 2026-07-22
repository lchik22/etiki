using Api.Domain;
using Api.Infrastructure;
using Api.Infrastructure.Outbox;
using Api.Infrastructure.Turnstile;
using Api.Modules.Compliance;
using Api.Modules.Payments;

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
    BookingQuoteResult? QuoteResult = null,
    Uri? CheckoutUrl = null);

public interface IBookingSubmissionService
{
    Task<BookingSubmissionResult> SubmitAsync(
        BookingSubmitRequest request,
        string? remoteIp,
        CancellationToken cancellationToken = default);

    Task<BookingSubmissionResult> SubmitManualAsync(
        AdminManualBookingRequest request,
        BookingActor actor,
        CancellationToken cancellationToken = default);
}

public sealed class BookingSubmissionService(
    AppDbContext db,
    IBookingQuoteService quoteService,
    IBookingDispatchService dispatchService,
    IBookingStateMachine stateMachine,
    IConsentRecorder consentRecorder,
    ITurnstileVerifier turnstileVerifier,
    IOutboxNudge outboxNudge,
    IPaymentGateway paymentGateway,
    IConfiguration configuration) : IBookingSubmissionService
{
    private readonly Uri _publicBaseUrl = BuildPublicBaseUrl(configuration);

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
            TurnstileActions.BookingSubmit,
            remoteIp,
            cancellationToken);
        if (verification != TurnstileVerificationResult.Verified)
        {
            return new BookingSubmissionResult(
                verification == TurnstileVerificationResult.Rejected
                    ? BookingSubmissionOutcome.VerificationRejected
                    : BookingSubmissionOutcome.VerificationUnavailable);
        }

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
            Status = BookingStatus.PendingPayment,
            Source = BookingSource.Web,
            PaymentMethod = PaymentMethod.Online,
            DispatchMode = dispatchMode,
            RequestedDriverId = request.DirectDriverId,
            PriceSnapshotJson = quote.PriceSnapshotJson,
            TotalTetri = quote.TotalTetri,
            AddOns = BuildAddOns(quote),
        };

        return await CreateCheckoutAsync(booking, cancellationToken);
    }

    public async Task<BookingSubmissionResult> SubmitManualAsync(
        AdminManualBookingRequest request,
        BookingActor actor,
        CancellationToken cancellationToken = default)
    {
        if (actor.Type != BookingActorType.Admin || actor.Id is null)
        {
            throw new InvalidOperationException("Manual bookings require an authenticated admin actor.");
        }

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
            AdminNotes = request.AdminNotes,
            ContactName = request.ContactName,
            ContactEmail = request.ContactEmail,
            ContactPhone = request.ContactPhone,
            Locale = "en",
            Status = BookingStatus.PendingConfirmation,
            Source = BookingSource.Manual,
            PaymentMethod = PaymentMethod.Offline,
            DispatchMode = dispatchMode,
            PriceSnapshotJson = quote.PriceSnapshotJson,
            TotalTetri = quote.TotalTetri,
            AddOns = BuildAddOns(quote),
        };

        return await CreateAndDispatchAsync(
            booking,
            request.DirectDriverId,
            actor,
            cancellationToken);
    }

    private async Task<BookingSubmissionResult> CreateAndDispatchAsync(
        Api.Domain.Booking booking,
        long? directDriverId,
        BookingActor actor,
        CancellationToken cancellationToken)
    {
        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
        await stateMachine.CreateAsync(booking, actor, ct: cancellationToken);
        var dispatch = await dispatchService.DispatchAsync(
            booking.Id,
            directDriverId,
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

    private async Task<BookingSubmissionResult> CreateCheckoutAsync(
        Api.Domain.Booking booking,
        CancellationToken cancellationToken)
    {
        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
        await stateMachine.CreateAsync(booking, BookingActor.Traveler, ct: cancellationToken);
        consentRecorder.AddBookingConsent(booking, booking.ContactEmail);

        var payment = new Payment
        {
            BookingId = booking.Id,
            Provider = paymentGateway.Provider,
            AmountTetri = booking.TotalTetri,
            Status = PaymentStatus.Created,
        };
        db.Payments.Add(payment);
        await db.SaveChangesAsync(cancellationToken);

        var checkout = await paymentGateway.CreateAsync(
            new CreatePaymentGatewayRequest(
                payment.Id,
                payment.AmountTetri,
                new Uri(_publicBaseUrl, "api/v1/payments/return"),
                new Uri(_publicBaseUrl, "api/v1/payments/callback")),
            cancellationToken);
        if (string.IsNullOrWhiteSpace(checkout.ProviderReference))
        {
            throw new PaymentGatewayException(
                "Payment checkout creation returned an empty provider reference.");
        }

        payment.ProviderReference = checkout.ProviderReference;
        if (!payment.TryAdvanceTo(PaymentStatus.Pending, DateTime.UtcNow))
        {
            throw new InvalidOperationException("A newly created payment could not enter pending state.");
        }

        await db.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        outboxNudge.Nudge();
        return new BookingSubmissionResult(
            BookingSubmissionOutcome.Submitted,
            booking,
            CheckoutUrl: checkout.RedirectUrl);
    }

    private static Uri BuildPublicBaseUrl(IConfiguration configuration)
    {
        var value = (configuration["App:PublicBaseUrl"] ?? "http://localhost:4200")
            .TrimEnd('/') + "/";
        if (!Uri.TryCreate(value, UriKind.Absolute, out var uri)
            || uri.Scheme is not ("http" or "https"))
        {
            throw new InvalidOperationException("App:PublicBaseUrl must be an absolute HTTP or HTTPS URL.");
        }

        return uri;
    }

    private static List<BookingAddOn> BuildAddOns(BookingQuote quote) => quote.AddOns
        .Select(addOn => new BookingAddOn
        {
            AddOnId = addOn.AddOnId,
            PriceTetri = addOn.Price.PriceTetri,
        })
        .ToList();
}
