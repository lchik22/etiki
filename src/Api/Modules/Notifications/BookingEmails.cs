using System.Globalization;
using System.Net;
using Api.Domain;
using Api.Modules.Booking;
using BookingEntity = Api.Domain.Booking;

namespace Api.Modules.Notifications;

/// <summary>Renders English traveler lifecycle messages from current booking data.</summary>
public static class BookingEmails
{
    public static EmailMessage Render(
        string messageType,
        BookingEntity booking,
        string deliveryKey,
        string manageUrl,
        ReceiptOptions? receiptOptions = null) => messageType switch
        {
            OutboxMessageTypes.EmailBookingReceived => Create(
                booking,
                messageType,
                deliveryKey,
                manageUrl,
                $"We received booking {booking.PublicCode}",
                "We received your booking request. A driver has not been confirmed yet."),
            OutboxMessageTypes.EmailBookingConfirmed => Confirmed(
                booking, messageType, deliveryKey, manageUrl, detailsUpdated: false),
            OutboxMessageTypes.EmailBookingDeclined => Create(
                booking,
                messageType,
                deliveryKey,
                manageUrl,
                $"Driver declined booking {booking.PublicCode}",
                "The selected driver could not accept your booking request."),
            OutboxMessageTypes.EmailBookingExpired => Create(
                booking,
                messageType,
                deliveryKey,
                manageUrl,
                $"Booking {booking.PublicCode} was not confirmed",
                "No driver confirmed your booking request within the confirmation window."),
            OutboxMessageTypes.EmailBookingCancelledByTraveler => Create(
                booking,
                messageType,
                deliveryKey,
                manageUrl,
                $"Booking {booking.PublicCode} cancelled",
                "Your booking has been cancelled."),
            OutboxMessageTypes.EmailBookingCancelledByDriver => Create(
                booking,
                messageType,
                deliveryKey,
                manageUrl,
                $"Driver cancellation for booking {booking.PublicCode}",
                "Your driver can no longer complete this trip. Our operations team has been notified."),
            OutboxMessageTypes.EmailDriverDetailsUpdated => Confirmed(
                booking, messageType, deliveryKey, manageUrl, detailsUpdated: true),
            OutboxMessageTypes.EmailTripReminder => Create(
                booking,
                messageType,
                deliveryKey,
                manageUrl,
                $"Trip reminder for booking {booking.PublicCode}",
                "Your confirmed trip is coming up."),
            OutboxMessageTypes.EmailPaymentReceipt => Receipt(
                booking,
                messageType,
                deliveryKey,
                manageUrl,
                receiptOptions ?? throw new InvalidOperationException(
                    "Receipt options are required to render a payment receipt.")),
            _ => throw new InvalidOperationException($"Unknown booking email type '{messageType}'."),
        };

    public static bool IsRelevant(string messageType, BookingEntity booking) => messageType switch
    {
        OutboxMessageTypes.EmailBookingReceived => true,
        OutboxMessageTypes.EmailBookingConfirmed => booking.Status == BookingStatus.Confirmed,
        OutboxMessageTypes.EmailBookingDeclined => booking.Status == BookingStatus.Declined,
        OutboxMessageTypes.EmailBookingExpired => booking.Status == BookingStatus.Expired,
        OutboxMessageTypes.EmailBookingCancelledByTraveler =>
            booking.Status == BookingStatus.CancelledByTraveler,
        OutboxMessageTypes.EmailBookingCancelledByDriver =>
            booking.Status == BookingStatus.CancelledByDriver,
        OutboxMessageTypes.EmailDriverDetailsUpdated => booking.Status == BookingStatus.Confirmed,
        OutboxMessageTypes.EmailTripReminder => booking.Status == BookingStatus.Confirmed,
        OutboxMessageTypes.EmailPaymentReceipt => booking.Payment?.CapturedAtUtc is not null,
        _ => throw new InvalidOperationException($"Unknown booking email type '{messageType}'."),
    };

    private static EmailMessage Receipt(
        BookingEntity booking,
        string messageType,
        string deliveryKey,
        string manageUrl,
        ReceiptOptions options)
    {
        var payment = booking.Payment
            ?? throw new InvalidOperationException(
                $"Booking {booking.Id} has no online payment for its receipt.");
        var capturedAtUtc = payment.CapturedAtUtc
            ?? throw new InvalidOperationException(
                $"Payment {payment.Id} has not been captured.");
        var snapshot = BookingPriceSnapshot.FromJson(booking.PriceSnapshotJson);
        if (snapshot.TotalTetri != booking.TotalTetri
            || snapshot.TotalTetri != payment.AmountTetri)
        {
            throw new InvalidOperationException(
                $"Payment {payment.Id} does not match booking {booking.Id}'s price snapshot.");
        }

        var capturedAt = capturedAtUtc.ToString(
            "yyyy-MM-dd HH:mm 'UTC'",
            CultureInfo.InvariantCulture);
        var routeDescription = $"{snapshot.Route.TitleEn} — {snapshot.VehicleClass.NameEn}";
        var lineItemsHtml = new List<string>
        {
            $"<tr><td>{Encode(routeDescription)}</td><td>{FormatGel(snapshot.Route.PriceTetri)}</td></tr>",
        };
        lineItemsHtml.AddRange(snapshot.AddOns.Select(addOn =>
            $"<tr><td>{Encode(addOn.NameEn)}</td><td>{FormatGel(addOn.PriceTetri)}</td></tr>"));
        var lineItemsText = new List<string>
        {
            $"{routeDescription}: {FormatGel(snapshot.Route.PriceTetri)}",
        };
        lineItemsText.AddRange(snapshot.AddOns.Select(addOn =>
            $"{addOn.NameEn}: {FormatGel(addOn.PriceTetri)}"));

        var html = $"""
            <p>Hello {Encode(booking.ContactName)},</p>
            <p>This receipt confirms that your payment was captured in GEL.</p>
            <h2>Receipt</h2>
            <ul>
              <li><strong>Receipt reference:</strong> {Encode(booking.PublicCode)}</li>
              <li><strong>Captured:</strong> {capturedAt}</li>
              <li><strong>Payment reference:</strong> {Encode(payment.ProviderReference ?? payment.Id.ToString(CultureInfo.InvariantCulture))}</li>
            </ul>
            <h2>Seller</h2>
            <ul>
              <li><strong>Legal name:</strong> {Encode(options.SellerLegalName)}</li>
              <li><strong>Tax ID:</strong> {Encode(options.SellerTaxId)}</li>
              <li><strong>Legal address:</strong> {Encode(options.SellerLegalAddress)}</li>
            </ul>
            <h2>Items</h2>
            <table>
              <thead><tr><th>Description</th><th>Amount</th></tr></thead>
              <tbody>{string.Join(string.Empty, lineItemsHtml)}</tbody>
              <tfoot><tr><th>Total charged</th><th>{FormatGel(snapshot.TotalTetri)}</th></tr></tfoot>
            </table>
            <p>Booking: {Encode(booking.PublicCode)} · Travel date: {booking.TravelDate:yyyy-MM-dd}</p>
            <p><a href="{Encode(manageUrl)}">View or manage your booking</a></p>
            """;
        var text = $"""
            Hello {booking.ContactName},

            This receipt confirms that your payment was captured in GEL.

            Receipt
            Receipt reference: {booking.PublicCode}
            Captured: {capturedAt}
            Payment reference: {payment.ProviderReference ?? payment.Id.ToString(CultureInfo.InvariantCulture)}

            Seller
            Legal name: {options.SellerLegalName}
            Tax ID: {options.SellerTaxId}
            Legal address: {options.SellerLegalAddress}

            Items
            {string.Join(Environment.NewLine, lineItemsText)}
            Total charged: {FormatGel(snapshot.TotalTetri)}

            Booking: {booking.PublicCode}
            Travel date: {booking.TravelDate:yyyy-MM-dd}

            View or manage your booking:
            {manageUrl}
            """;

        return new EmailMessage(
            booking.ContactEmail,
            $"Payment receipt for booking {booking.PublicCode}",
            html,
            messageType,
            booking.Id,
            text,
            deliveryKey);
    }

    private static EmailMessage Confirmed(
        BookingEntity booking,
        string messageType,
        string deliveryKey,
        string manageUrl,
        bool detailsUpdated)
    {
        var driver = booking.Driver
            ?? throw new InvalidOperationException(
                $"Booking {booking.Id} needs a confirmed driver before its email can be sent.");
        var vehicle = driver.Vehicles
            .Where(item => item.VehicleClassId == booking.VehicleClassId)
            .OrderBy(item => item.Id)
            .FirstOrDefault()
            ?? throw new InvalidOperationException(
                $"Driver {driver.Id} has no vehicle matching booking {booking.Id}.");
        var phone = driver.User?.PhoneNumber;
        if (string.IsNullOrWhiteSpace(phone))
        {
            throw new InvalidOperationException(
                $"Driver {driver.Id} has no contact phone for booking {booking.Id}.");
        }
        var photoHtml = Driver.HasProfilePhoto(driver.Photo)
            ? $"<li><strong>Photo reference:</strong> {Encode(driver.Photo!)}</li>"
            : string.Empty;
        var photoText = Driver.HasProfilePhoto(driver.Photo)
            ? $"\nPhoto reference: {driver.Photo}"
            : string.Empty;

        var intro = detailsUpdated
            ? "Your booking now has a different driver. The current details are below."
            : "Your driver is confirmed.";
        var subject = detailsUpdated
            ? $"Updated driver for booking {booking.PublicCode}"
            : $"Booking {booking.PublicCode} confirmed";
        var driverHtml = $"""
            <h2>Driver details</h2>
            <ul>
              <li><strong>Name:</strong> {Encode(driver.DisplayName)}</li>
              {photoHtml}
              <li><strong>Vehicle:</strong> {Encode(vehicle.Make)} {Encode(vehicle.Model)} ({vehicle.Year})</li>
              <li><strong>Plate:</strong> {Encode(vehicle.Plate)}</li>
              <li><strong>Phone:</strong> {Encode(phone)}</li>
            </ul>
            """;
        var driverText = $"""
            Driver details
            Name: {driver.DisplayName}{photoText}
            Vehicle: {vehicle.Make} {vehicle.Model} ({vehicle.Year})
            Plate: {vehicle.Plate}
            Phone: {phone}
            """;

        return Create(
            booking, messageType, deliveryKey, manageUrl, subject, intro, driverHtml, driverText);
    }

    private static EmailMessage Create(
        BookingEntity booking,
        string messageType,
        string deliveryKey,
        string manageUrl,
        string subject,
        string intro,
        string extraHtml = "",
        string extraText = "")
    {
        var addOnsHtml = booking.AddOns.Count == 0
            ? string.Empty
            : $"<li><strong>Add-ons:</strong> {string.Join(", ", booking.AddOns.Select(item => Encode(item.AddOn.NameEn)))}</li>";
        var addOnsText = booking.AddOns.Count == 0
            ? string.Empty
            : $"\nAdd-ons: {string.Join(", ", booking.AddOns.Select(item => item.AddOn.NameEn))}";
        var html = $"""
            <p>Hello {Encode(booking.ContactName)},</p>
            <p>{Encode(intro)}</p>
            <h2>Trip details</h2>
            <ul>
              <li><strong>Booking:</strong> {Encode(booking.PublicCode)}</li>
              <li><strong>Route:</strong> {Encode(booking.RouteProduct.TitleEn)}</li>
              <li><strong>Pickup:</strong> {booking.TravelDate:yyyy-MM-dd} at {booking.PickupTime:HH:mm} (Asia/Tbilisi)</li>
              <li><strong>Pickup location:</strong> {Encode(booking.PickupText)}</li>
              <li><strong>Passengers:</strong> {booking.Pax}</li>
              <li><strong>Vehicle class:</strong> {Encode(booking.VehicleClass.NameEn)}</li>
              {addOnsHtml}
            </ul>
            {extraHtml}
            <p><a href="{Encode(manageUrl)}">View or manage your booking</a></p>
            """;
        var text = $"""
            Hello {booking.ContactName},

            {intro}

            Trip details
            Booking: {booking.PublicCode}
            Route: {booking.RouteProduct.TitleEn}
            Pickup: {booking.TravelDate:yyyy-MM-dd} at {booking.PickupTime:HH:mm} (Asia/Tbilisi)
            Pickup location: {booking.PickupText}
            Passengers: {booking.Pax}
            Vehicle class: {booking.VehicleClass.NameEn}{addOnsText}

            {extraText}

            View or manage your booking:
            {manageUrl}
            """;

        return new EmailMessage(
            booking.ContactEmail,
            subject,
            html,
            messageType,
            booking.Id,
            text,
            deliveryKey);
    }

    private static string Encode(string value) => WebUtility.HtmlEncode(value);

    private static string FormatGel(int tetri) =>
        $"{(tetri / 100m).ToString("0.00", CultureInfo.InvariantCulture)} GEL";
}
