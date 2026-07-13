using System.Net;
using Api.Domain;

namespace Api.Modules.Notifications;

public static class TelegramDispatchCardRenderer
{
    public static TelegramMessage Render(BookingDispatchOffer offer)
        => Render(offer, $"🚐 <b>ახალი შეკვეთა {Encode(offer.Booking.PublicCode)}</b>");

    public static TelegramMessage RenderReminder(BookingDispatchOffer offer)
        => Render(offer, $"🔔 <b>შეხსენება: შეკვეთა {Encode(offer.Booking.PublicCode)}</b>");

    private static TelegramMessage Render(BookingDispatchOffer offer, string header)
    {
        var booking = offer.Booking;
        var addOns = booking.AddOns.Count == 0
            ? "—"
            : string.Join(", ", booking.AddOns.Select(item => Encode(item.AddOn.NameEn)));
        var text = $"""
            {header}

            <b>მარშრუტი:</b> {Encode(booking.RouteProduct.TitleEn)}
            <b>თარიღი:</b> {booking.TravelDate:yyyy-MM-dd}
            <b>აყვანა:</b> {booking.PickupTime:HH:mm} — {Encode(booking.PickupText)}
            <b>მგზავრები:</b> {booking.Pax}
            <b>კლასი:</b> {Encode(booking.VehicleClass.NameEn)}
            <b>დამატებები:</b> {addOns}
            """;

        return new TelegramMessage(
            offer.Driver.TelegramChatId
                ?? throw new TelegramDeliveryException("Driver has not linked a Telegram chat."),
            text,
            [
                new TelegramInlineButton("✅ დადასტურება", $"offer:{offer.Id}:confirm"),
                new TelegramInlineButton("❌ უარი", $"offer:{offer.Id}:decline"),
            ]);
    }

    public static TelegramMessage RenderCurrentStatus(BookingDispatchOffer offer)
    {
        var card = Render(offer);
        var status = offer.Status switch
        {
            DispatchOfferStatus.Confirmed => "✅ დადასტურებულია",
            DispatchOfferStatus.Declined when offer.DeclineReason == OfferDeclineReasons.DateConflict =>
                "⚠️ ამ თარიღზე უკვე გაქვთ მგზავრობა",
            DispatchOfferStatus.Declined when offer.DeclineReason == OfferDeclineReasons.AvailabilityConflict =>
                "⚠️ ეს თარიღი თქვენს კალენდარში დაბლოკილია",
            DispatchOfferStatus.Declined => "❌ უარი დაფიქსირდა",
            DispatchOfferStatus.Superseded => "⛔ შეკვეთა უკვე აღებულია",
            DispatchOfferStatus.Expired => "⌛ მოთხოვნა დასრულებულია",
            _ => throw new InvalidOperationException($"Offer status {offer.Status} does not close a dispatch card."),
        };
        return card with { Text = $"{card.Text}\n\n<b>{status}</b>", Buttons = [] };
    }

    private static string Encode(string value) => WebUtility.HtmlEncode(value);
}
