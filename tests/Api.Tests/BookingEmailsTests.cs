using Api.Domain;
using Api.Modules.Notifications;
using FluentAssertions;
using BookingEntity = Api.Domain.Booking;

namespace Api.Tests;

public class BookingEmailsTests
{
    private const string ManageUrl =
        "https://example.test/en/bookings/manage#token=view-token";

    public static TheoryData<string, string> LifecycleTypes => new()
    {
        { OutboxMessageTypes.EmailBookingReceived, "received" },
        { OutboxMessageTypes.EmailBookingConfirmed, "confirmed" },
        { OutboxMessageTypes.EmailBookingDeclined, "declined" },
        { OutboxMessageTypes.EmailBookingExpired, "not confirmed" },
        { OutboxMessageTypes.EmailBookingCancelledByTraveler, "cancelled" },
        { OutboxMessageTypes.EmailBookingCancelledByDriver, "cancellation" },
        { OutboxMessageTypes.EmailDriverDetailsUpdated, "Updated driver" },
        { OutboxMessageTypes.EmailTripReminder, "reminder" },
    };

    [Theory]
    [MemberData(nameof(LifecycleTypes))]
    public void Render_ShouldBuildHtmlAndText_ForEveryLifecycleType(
        string messageType,
        string subjectFragment)
    {
        var booking = CreateBooking();

        var message = BookingEmails.Render(
            messageType, booking, "delivery-key", ManageUrl);

        message.To.Should().Be("traveler@example.test");
        message.Template.Should().Be(messageType);
        message.BookingId.Should().Be(42);
        message.DeliveryKey.Should().Be("delivery-key");
        message.Subject.Should().ContainEquivalentOf(subjectFragment);
        message.HtmlBody.Should().Contain("GT-2026-000042");
        message.HtmlBody.Should().Contain("Tbilisi &lt; Test");
        message.HtmlBody.Should().Contain("Hotel &amp; Lobby");
        message.TextBody.Should().Contain("GT-2026-000042");
        message.HtmlBody.Should().Contain(ManageUrl);
        message.TextBody.Should().Contain(ManageUrl);
    }

    [Fact]
    public void Confirmed_ShouldIncludeCurrentDriverVehiclePlatePhotoAndPhone()
    {
        var message = BookingEmails.Render(
            OutboxMessageTypes.EmailBookingConfirmed,
            CreateBooking(),
            "delivery-key",
            ManageUrl);

        message.HtmlBody.Should().Contain("Driver &amp; Guide");
        message.HtmlBody.Should().Contain("images/driver&lt;1&gt;.webp");
        message.HtmlBody.Should().Contain("Mercedes Vito");
        message.HtmlBody.Should().Contain("TEST&lt;42&gt;");
        message.HtmlBody.Should().Contain("+995 555 000 042");
        message.HtmlBody.Should().NotContain("<script>");
        message.TextBody.Should().Contain("Photo reference: images/driver<1>.webp");
    }

    [Fact]
    public void Confirmed_ShouldOmitPhoto_WhenReferenceIsUnavailable()
    {
        var booking = CreateBooking();
        booking.Driver!.Photo = null;

        var message = BookingEmails.Render(
            OutboxMessageTypes.EmailBookingConfirmed,
            booking,
            "delivery-key",
            ManageUrl);

        message.HtmlBody.Should().NotContain("Photo reference:");
        message.TextBody.Should().NotContain("Photo reference:");
        message.HtmlBody.Should().Contain("Driver &amp; Guide");
        message.HtmlBody.Should().Contain("Mercedes Vito");
        message.HtmlBody.Should().Contain("TEST&lt;42&gt;");
        message.HtmlBody.Should().Contain("+995 555 000 042");
    }

    [Theory]
    [InlineData(OutboxMessageTypes.EmailBookingConfirmed, BookingStatus.CancelledByDriver, false)]
    [InlineData(OutboxMessageTypes.EmailTripReminder, BookingStatus.Completed, false)]
    [InlineData(OutboxMessageTypes.EmailBookingExpired, BookingStatus.Expired, true)]
    [InlineData(OutboxMessageTypes.EmailBookingCancelledByTraveler, BookingStatus.CancelledByTraveler, true)]
    [InlineData(OutboxMessageTypes.EmailBookingReceived, BookingStatus.CancelledByTraveler, true)]
    public void IsRelevant_ShouldRejectContradictoryCurrentState(
        string messageType,
        BookingStatus status,
        bool expected)
    {
        BookingEmails.IsRelevant(messageType, status).Should().Be(expected);
    }

    [Fact]
    public void DeliveryKey_ShouldBeStableUuidV5_FromImmutableOutboxFields()
    {
        var message = new OutboxMessage
        {
            Id = 123,
            Type = OutboxMessageTypes.EmailBookingReceived,
            CreatedAtUtc = new DateTime(2026, 7, 13, 10, 30, 0, DateTimeKind.Utc),
        };

        var first = EmailDeliveryKey.For(message);
        var second = EmailDeliveryKey.For(message);

        first.Should().Be(second);
        Guid.TryParse(first, out _).Should().BeTrue();
        first[14].Should().Be('5');
        EmailDeliveryKey.For(WithDifferentId()).Should().NotBe(first);

        OutboxMessage WithDifferentId() => new()
        {
            Id = message.Id + 1,
            Type = message.Type,
            CreatedAtUtc = message.CreatedAtUtc,
        };
    }

    private static BookingEntity CreateBooking()
    {
        var vehicleClass = new VehicleClass { Id = 1, Code = "minivan", NameEn = "Minivan" };
        var driver = new Driver
        {
            Id = 7,
            DisplayName = "Driver & Guide",
            Photo = "images/driver<1>.webp",
            User = new AppUser { PhoneNumber = "+995 555 000 042" },
        };
        driver.Vehicles.Add(new Vehicle
        {
            Id = 8,
            DriverId = driver.Id,
            VehicleClassId = vehicleClass.Id,
            Make = "Mercedes",
            Model = "Vito",
            Year = 2025,
            Plate = "TEST<42>",
        });
        return new BookingEntity
        {
            Id = 42,
            PublicCode = "GT-2026-000042",
            RouteProduct = new RouteProduct { TitleEn = "Tbilisi < Test" },
            TravelDate = new DateOnly(2026, 9, 12),
            PickupTime = new TimeOnly(9, 30),
            PickupText = "Hotel & Lobby<script>",
            Pax = 3,
            VehicleClassId = vehicleClass.Id,
            VehicleClass = vehicleClass,
            ContactName = "Traveler <One>",
            ContactEmail = "traveler@example.test",
            Driver = driver,
        };
    }
}
