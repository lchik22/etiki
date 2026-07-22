namespace Api.Domain;

/// <summary>
/// The message vocabulary shared between outbox writers (the booking state
/// machine and, later, sweeps) and the delivery handlers. Payload shapes are
/// noted per type; all values are identifiers, never contact data or rendered
/// content.
/// </summary>
public static class OutboxMessageTypes
{
    /// <summary>Send a booking request card to one driver. Payload: offerId.</summary>
    public const string TelegramDispatchOffer = "telegram.dispatch-offer";

    /// <summary>Remind one driver about a still-open request. Payload: offerId.</summary>
    public const string TelegramDispatchReminder = "telegram.dispatch-reminder";

    /// <summary>Traveler email: request received. Payload: bookingId.</summary>
    public const string EmailBookingReceived = "email.booking-received";

    /// <summary>Traveler email: driver confirmed, with driver and vehicle details. Payload: bookingId.</summary>
    public const string EmailBookingConfirmed = "email.booking-confirmed";

    /// <summary>Traveler email: the chosen driver declined. Payload: bookingId.</summary>
    public const string EmailBookingDeclined = "email.booking-declined";

    /// <summary>Traveler email: no driver confirmed in time. Payload: bookingId.</summary>
    public const string EmailBookingExpired = "email.booking-expired";

    /// <summary>Traveler email: cancellation confirmation. Payload: bookingId.</summary>
    public const string EmailBookingCancelledByTraveler = "email.booking-cancelled-by-traveler";

    /// <summary>Traveler email: the trip was cancelled on the driver's side. Payload: bookingId.</summary>
    public const string EmailBookingCancelledByDriver = "email.booking-cancelled-by-driver";

    /// <summary>Traveler email: updated driver details after a reassignment. Payload: bookingId.</summary>
    public const string EmailDriverDetailsUpdated = "email.driver-details-updated";

    /// <summary>Traveler email: the confirmed trip starts in about 24 hours. Payload: bookingId.</summary>
    public const string EmailTripReminder = "email.trip-reminder";

    /// <summary>Traveler email: submit one review for a completed booking. Payload: bookingId.</summary>
    public const string EmailReviewInvitation = "email.review-invitation";

    /// <summary>Traveler email: GEL payment receipt after capture. Payload: bookingId.</summary>
    public const string EmailPaymentReceipt = "email.payment-receipt";

    /// <summary>Driver Telegram reminder for a confirmed trip. Payload: bookingId.</summary>
    public const string TelegramTripReminder = "telegram.trip-reminder";

    /// <summary>Edit a dispatch card to its current terminal/handled offer status. Payload: offerId.</summary>
    public const string TelegramOfferStatusChanged = "telegram.offer-status-changed";

    /// <summary>Ops channel notification. Payload: kind (see <see cref="OpsAlertKinds"/>), bookingId, optional offerId.</summary>
    public const string OpsAlert = "ops.alert";

    /// <summary>Ops channel: a traveler asked for a trip outside the catalog. Payload: requestId.</summary>
    public const string OpsCustomTripRequest = "ops.custom-trip-request";

    /// <summary>Ops channel: someone applied to drive. Payload: applicationId.</summary>
    public const string OpsDriverApplication = "ops.driver-application";

    /// <summary>Authenticate and resolve one persisted provider callback. Payload: paymentEventId.</summary>
    public const string PaymentResolveCallback = "payment.resolve-callback";

    /// <summary>Capture the authorization for a confirmed booking. Payload: bookingId.</summary>
    public const string PaymentCapture = "payment.capture";

    /// <summary>
    /// Create or resume an idempotent refund. Payload contains exactly one of
    /// bookingId, paymentEventId, captureMessageId, or refundId.
    /// </summary>
    public const string PaymentInitiateRefund = "payment.initiate-refund";

    /// <summary>Recheck and report a gateway/local mismatch. Payload: paymentId.</summary>
    public const string PaymentReconciliationMismatch = "payment.reconciliation-mismatch";
}

/// <summary>Discriminates ops-channel alerts within the single ops.alert message type.</summary>
public static class OpsAlertKinds
{
    public const string BookingConfirmationEscalated = "booking-confirmation-escalated";

    public const string BookingDeclined = "booking-declined";

    public const string BookingExpired = "booking-expired";

    public const string BookingCancelledByTraveler = "booking-cancelled-by-traveler";

    public const string BookingCancelledByDriver = "booking-cancelled-by-driver";

    /// <summary>A confirming driver's still-pending offers on other same-date bookings were withdrawn.</summary>
    public const string CrossDateOffersSuperseded = "cross-date-offers-superseded";

    /// <summary>A dispatch card repeatedly failed delivery; automatic retries continue.</summary>
    public const string DispatchOfferSendFailed = "dispatch-offer-send-failed";

    public const string PaymentLateSuccess = "payment-late-success";

    public const string PaymentCaptureFailed = "payment-capture-failed";

    public const string PaymentRefundFailed = "payment-refund-failed";

    public const string PaymentDispatchUnavailable = "payment-dispatch-unavailable";
}
