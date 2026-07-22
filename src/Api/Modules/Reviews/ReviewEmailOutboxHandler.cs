using System.Net;
using System.Text.Json;
using Api.Domain;
using Api.Infrastructure;
using Api.Infrastructure.Outbox;
using Api.Modules.Notifications;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace Api.Modules.Reviews;

public sealed class ReviewEmailOutboxHandler(
    AppDbContext db,
    IEmailSender emailSender,
    IReviewLinkService links,
    IOptions<ReviewOptions> options) : IOutboxMessageHandler
{
    public string Type => OutboxMessageTypes.EmailReviewInvitation;

    public async Task HandleAsync(OutboxMessage message, CancellationToken cancellationToken)
    {
        var bookingId = ReadBookingId(message.PayloadJson);
        var booking = await db.Bookings
            .AsNoTracking()
            .Include(row => row.RouteProduct)
            .Include(row => row.Driver)
            .SingleOrDefaultAsync(row => row.Id == bookingId, cancellationToken)
            ?? throw new InvalidOperationException($"Booking {bookingId} does not exist.");

        // A submitted review makes a delayed or redelivered invitation inert.
        if (booking.PersonalDataErasedAtUtc is not null
            || booking.Status != BookingStatus.Completed
            || booking.Driver is null
            || await db.Reviews.AnyAsync(
                review => review.BookingId == booking.Id,
                cancellationToken))
        {
            return;
        }

        var reviewUrl = links.IssueSubmitUrl(booking.Id, booking.Locale);
        await emailSender.SendAsync(
            Render(
                booking,
                reviewUrl,
                options.Value.TokenLifetimeDays,
                EmailDeliveryKey.For(message)),
            cancellationToken);
    }

    private static EmailMessage Render(
        Api.Domain.Booking booking,
        string reviewUrl,
        int tokenLifetimeDays,
        string deliveryKey)
    {
        var name = WebUtility.HtmlEncode(booking.ContactName);
        var route = WebUtility.HtmlEncode(booking.RouteProduct.TitleEn);
        var driver = WebUtility.HtmlEncode(booking.Driver!.DisplayName);
        var url = WebUtility.HtmlEncode(reviewUrl);
        var html = $"""
            <p>Hello {name},</p>
            <p>How was your trip on {route} with {driver}?</p>
            <p>Your feedback helps future travelers choose confidently.</p>
            <p><a href="{url}">Rate your trip</a></p>
            <p>This single-use link expires in {tokenLifetimeDays} days.</p>
            """;
        var text = $"""
            Hello {booking.ContactName},

            How was your trip on {booking.RouteProduct.TitleEn} with {booking.Driver.DisplayName}?
            Your feedback helps future travelers choose confidently.

            Rate your trip:
            {reviewUrl}

            This single-use link expires in {tokenLifetimeDays} days.
            """;

        return new EmailMessage(
            booking.ContactEmail,
            $"Review your trip {booking.PublicCode}",
            html,
            OutboxMessageTypes.EmailReviewInvitation,
            booking.Id,
            text,
            deliveryKey);
    }

    private static long ReadBookingId(string payloadJson)
    {
        using var payload = JsonDocument.Parse(payloadJson);
        if (!payload.RootElement.TryGetProperty("bookingId", out var value)
            || !value.TryGetInt64(out var bookingId))
        {
            throw new InvalidOperationException("Review invitation payload is missing bookingId.");
        }

        return bookingId;
    }
}
