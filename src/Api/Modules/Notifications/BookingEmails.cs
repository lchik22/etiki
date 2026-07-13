using System.Net;
using Api.Domain;
using BookingEntity = Api.Domain.Booking;

namespace Api.Modules.Notifications;

/// <summary>Renders English traveler lifecycle messages from current booking data.</summary>
public static class BookingEmails
{
    public static EmailMessage Render(
        string messageType,
        BookingEntity booking,
        string deliveryKey,
        string manageUrl) => messageType switch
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
        _ => throw new InvalidOperationException($"Unknown booking email type '{messageType}'."),
    };

    public static bool IsRelevant(string messageType, BookingStatus currentStatus) => messageType switch
    {
        OutboxMessageTypes.EmailBookingReceived => true,
        OutboxMessageTypes.EmailBookingConfirmed => currentStatus == BookingStatus.Confirmed,
        OutboxMessageTypes.EmailBookingDeclined => currentStatus == BookingStatus.Declined,
        OutboxMessageTypes.EmailBookingExpired => currentStatus == BookingStatus.Expired,
        OutboxMessageTypes.EmailBookingCancelledByTraveler =>
            currentStatus == BookingStatus.CancelledByTraveler,
        OutboxMessageTypes.EmailBookingCancelledByDriver =>
            currentStatus == BookingStatus.CancelledByDriver,
        OutboxMessageTypes.EmailDriverDetailsUpdated => currentStatus == BookingStatus.Confirmed,
        OutboxMessageTypes.EmailTripReminder => currentStatus == BookingStatus.Confirmed,
        _ => throw new InvalidOperationException($"Unknown booking email type '{messageType}'."),
    };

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
}
