using System.Text.Json;
using Api.Domain;
using Api.Infrastructure;
using Api.Infrastructure.Outbox;
using Api.Modules.Booking;
using Api.Modules.Notifications;
using FluentAssertions;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using BookingEntity = Api.Domain.Booking;

namespace Api.Tests;

public class BookingEmailOutboxHandlerTests(
    BookingEmailApiFactory factory) : IClassFixture<BookingEmailApiFactory>, IAsyncLifetime
{
    public async Task InitializeAsync()
    {
        factory.Emails.Reset();
        await WithDbAsync(async db =>
        {
            await db.OutboxMessages.ExecuteDeleteAsync();
            return 0;
        });
    }

    public Task DisposeAsync() => Task.CompletedTask;

    [Fact]
    public void Registration_ShouldCoverEveryBookingEmailType()
    {
        using var scope = factory.Services.CreateScope();
        var registeredTypes = scope.ServiceProvider.GetServices<IOutboxMessageHandler>()
            .Select(handler => handler.Type)
            .ToList();

        registeredTypes.Should().Contain(BookingEmailOutboxHandler.MessageTypes);
        BookingEmailOutboxHandler.MessageTypes.Should().OnlyHaveUniqueItems();
    }

    [Fact]
    public async Task ConfirmedEmail_ShouldLoadFreshDriverAndVehicleDetails_AtDeliveryTime()
    {
        var item = await CreateConfirmedBookingAsync();
        await WithDbAsync(async db =>
        {
            var driver = await db.Drivers
                .Include(row => row.User)
                .Include(row => row.Vehicles)
                .SingleAsync(row => row.Id == item.DriverId);
            driver.DisplayName = "Current Driver";
            driver.Photo = "images/current-driver.webp";
            driver.User!.PhoneNumber = "+995 555 777 888";
            var vehicle = driver.Vehicles.Single();
            vehicle.Make = "Current";
            vehicle.Model = "Minivan";
            vehicle.Plate = "NEW777";
            await db.OutboxMessages
                .Where(message => message.Id != item.ConfirmedMessageId)
                .ExecuteDeleteAsync();
            await db.SaveChangesAsync();
            return 0;
        });

        (await ProcessDueAsync()).Should().Be(1);

        var delivery = factory.Emails.Messages.Should().ContainSingle().Which;
        delivery.Template.Should().Be(OutboxMessageTypes.EmailBookingConfirmed);
        delivery.BookingId.Should().Be(item.BookingId);
        delivery.DeliveryKey.Should().MatchRegex(
            "^[0-9a-f]{8}-[0-9a-f]{4}-5[0-9a-f]{3}-[89ab][0-9a-f]{3}-[0-9a-f]{12}$");
        delivery.HtmlBody.Should().Contain("Current Driver");
        delivery.HtmlBody.Should().Contain("images/current-driver.webp");
        delivery.HtmlBody.Should().Contain("Current Minivan");
        delivery.HtmlBody.Should().Contain("NEW777");
        delivery.HtmlBody.Should().Contain("+995 555 777 888");
        delivery.HtmlBody.Should().Contain("/en/bookings/manage#token=");
        delivery.HtmlBody.Should().NotContain("/en/bookings/manage?token=");

        await WithDbAsync(async db =>
        {
            var outbox = await db.OutboxMessages.SingleAsync(row => row.Id == item.ConfirmedMessageId);
            outbox.ProcessedAtUtc.Should().NotBeNull();
            using var payload = JsonDocument.Parse(outbox.PayloadJson);
            payload.RootElement.EnumerateObject().Select(property => property.Name)
                .Should().Equal("bookingId");
            return 0;
        });
    }

    [Fact]
    public async Task ConfirmedEmail_ShouldDeliverWithoutPhoto_WhenDriverIsSuspendedBeforeDelivery()
    {
        var item = await CreateConfirmedBookingAsync();
        await WithDbAsync(async db =>
        {
            var driver = await db.Drivers.SingleAsync(row => row.Id == item.DriverId);
            driver.Status = DriverStatus.Suspended;
            driver.Photo = null;
            await db.OutboxMessages
                .Where(message => message.Id != item.ConfirmedMessageId)
                .ExecuteDeleteAsync();
            await db.SaveChangesAsync();
            return 0;
        });

        (await ProcessDueAsync()).Should().Be(1);

        var delivery = factory.Emails.Messages.Should().ContainSingle().Which;
        delivery.HtmlBody.Should().NotContain("Photo reference:");
        delivery.TextBody.Should().NotContain("Photo reference:");
        delivery.HtmlBody.Should().Contain("Initial Driver");
        delivery.HtmlBody.Should().Contain("Initial Vehicle");
        delivery.HtmlBody.Should().Contain("+995 555 000 111");
    }

    [Fact]
    public async Task ConfirmedEmail_ShouldRetryUntilRequiredDriverPhoneExists()
    {
        var item = await CreateConfirmedBookingAsync();
        await WithDbAsync(async db =>
        {
            var user = await db.Users.SingleAsync(row => row.Id == item.UserId);
            user.PhoneNumber = null;
            await db.OutboxMessages
                .Where(message => message.Id != item.ConfirmedMessageId)
                .ExecuteDeleteAsync();
            await db.SaveChangesAsync();
            return 0;
        });

        await ProcessDueAsync();
        factory.Emails.Messages.Should().BeEmpty();
        var failed = await WithDbAsync(db => db.OutboxMessages.AsNoTracking()
            .SingleAsync(row => row.Id == item.ConfirmedMessageId));
        failed.ProcessedAtUtc.Should().BeNull();
        failed.LastError.Should().Contain("no contact phone");

        await WithDbAsync(async db =>
        {
            var user = await db.Users.SingleAsync(row => row.Id == item.UserId);
            user.PhoneNumber = "+995 555 999 000";
            var message = await db.OutboxMessages.SingleAsync(row => row.Id == item.ConfirmedMessageId);
            message.NextAttemptAtUtc = DateTime.UtcNow.AddMinutes(-1);
            await db.SaveChangesAsync();
            return 0;
        });

        await ProcessDueAsync();
        factory.Emails.Messages.Should().ContainSingle()
            .Which.HtmlBody.Should().Contain("+995 555 999 000");
    }

    [Fact]
    public async Task ConfirmedEmail_ShouldBecomeInert_WhenBookingWasCancelledBeforeDelivery()
    {
        var item = await CreateConfirmedBookingAsync();
        using (var scope = factory.Services.CreateScope())
        {
            var machine = scope.ServiceProvider.GetRequiredService<IBookingStateMachine>();
            (await machine.CancelByDriverAsync(
                item.BookingId, BookingActor.ForAdmin(1), "driver unavailable"))
                .Should().Be(BookingCancelOutcome.Cancelled);
        }
        await WithDbAsync(async db =>
        {
            await db.OutboxMessages
                .Where(message => message.Id != item.ConfirmedMessageId)
                .ExecuteDeleteAsync();
            return 0;
        });

        (await ProcessDueAsync()).Should().Be(1);

        factory.Emails.Messages.Should().BeEmpty();
        (await WithDbAsync(db => db.OutboxMessages.AsNoTracking()
            .SingleAsync(row => row.Id == item.ConfirmedMessageId)))
            .ProcessedAtUtc.Should().NotBeNull();
    }

    [Fact]
    public async Task ConfirmedEmail_ShouldBecomeInert_WhenTravelerDataWasErased()
    {
        var item = await CreateConfirmedBookingAsync();
        await WithDbAsync(async db =>
        {
            var booking = await db.Bookings.SingleAsync(row => row.Id == item.BookingId);
            booking.PersonalDataErasedAtUtc = DateTime.UtcNow;
            await db.OutboxMessages
                .Where(message => message.Id != item.ConfirmedMessageId)
                .ExecuteDeleteAsync();
            await db.SaveChangesAsync();
            return 0;
        });

        (await ProcessDueAsync()).Should().Be(1);

        factory.Emails.Messages.Should().BeEmpty();
        (await WithDbAsync(db => db.OutboxMessages.AsNoTracking()
            .SingleAsync(row => row.Id == item.ConfirmedMessageId)))
            .ProcessedAtUtc.Should().NotBeNull();
    }

    private async Task<ConfirmedBooking> CreateConfirmedBookingAsync()
    {
        var suffix = Guid.NewGuid().ToString("n");
        long userId;
        using (var scope = factory.Services.CreateScope())
        {
            var userManager = scope.ServiceProvider.GetRequiredService<UserManager<AppUser>>();
            var user = new AppUser
            {
                UserName = $"email-driver-{suffix}@example.test",
                Email = $"email-driver-{suffix}@example.test",
                EmailConfirmed = true,
                PhoneNumber = "+995 555 000 111",
            };
            (await userManager.CreateAsync(user, "Driver#Email1")).Succeeded.Should().BeTrue();
            userId = user.Id;
        }

        var values = await WithDbAsync(async db =>
        {
            var place = new Place
            {
                Slug = $"email-place-{suffix}",
                NameEn = "Email Test Place",
                Region = "Test",
            };
            db.Places.Add(place);
            await db.SaveChangesAsync();
            var route = new RouteProduct
            {
                Slug = $"email-route-{suffix}",
                TitleEn = "Email Test Route",
                SummaryEn = "Synthetic route for lifecycle email tests.",
                Type = RouteType.Transfer,
                DurationHours = 2,
                DeparturePlaceId = place.Id,
                Published = true,
            };
            var driver = new Driver
            {
                UserId = userId,
                DisplayName = "Initial Driver",
                Photo = "images/initial-driver.webp",
                Status = DriverStatus.Active,
            };
            db.AddRange(route, driver);
            await db.SaveChangesAsync();
            db.Vehicles.Add(new Vehicle
            {
                DriverId = driver.Id,
                VehicleClassId = 1,
                Make = "Initial",
                Model = "Vehicle",
                Year = 2025,
                Plate = $"EM{driver.Id}",
                Seats = 4,
            });
            await db.SaveChangesAsync();
            return (RouteId: route.Id, DriverId: driver.Id);
        });

        var booking = new BookingEntity
        {
            RouteProductId = values.RouteId,
            VehicleClassId = 1,
            TravelDate = DateOnly.FromDateTime(DateTime.UtcNow.AddDays(30)),
            PickupTime = new TimeOnly(10, 0),
            PickupText = "Email pickup",
            Pax = 2,
            ContactName = "Email Traveler",
            ContactEmail = $"email-traveler-{suffix}@example.test",
            ContactPhone = "+995 000 000 000",
            Status = BookingStatus.PendingConfirmation,
            Source = BookingSource.Web,
            PaymentMethod = PaymentMethod.Offline,
            DispatchMode = DispatchMode.Direct,
            PriceSnapshotJson = """{"totalTetri":25000}""",
            TotalTetri = 25000,
        };
        long bookingId;
        using (var scope = factory.Services.CreateScope())
        {
            bookingId = (await scope.ServiceProvider.GetRequiredService<IBookingStateMachine>()
                .CreateAsync(booking, BookingActor.Traveler)).Id;
        }
        var offerId = await WithDbAsync(async db =>
        {
            var offer = new BookingDispatchOffer
            {
                BookingId = bookingId,
                DriverId = values.DriverId,
                TelegramMessageId = 1234,
            };
            db.BookingDispatchOffers.Add(offer);
            await db.SaveChangesAsync();
            return offer.Id;
        });
        using (var scope = factory.Services.CreateScope())
        {
            (await scope.ServiceProvider.GetRequiredService<IBookingStateMachine>()
                .ConfirmOfferAsync(offerId)).Should().Be(OfferActionResult.Confirmed);
        }

        var messageId = await WithDbAsync(db => db.OutboxMessages
            .Where(message => message.Type == OutboxMessageTypes.EmailBookingConfirmed
                && EF.Functions.JsonContains(message.PayloadJson, $$"""{"bookingId":{{bookingId}}}"""))
            .Select(message => message.Id)
            .SingleAsync());
        return new ConfirmedBooking(bookingId, values.DriverId, userId, messageId);
    }

    private async Task<T> WithDbAsync<T>(Func<AppDbContext, Task<T>> action)
    {
        using var scope = factory.Services.CreateScope();
        return await action(scope.ServiceProvider.GetRequiredService<AppDbContext>());
    }

    private async Task<int> ProcessDueAsync()
    {
        using var scope = factory.Services.CreateScope();
        return await scope.ServiceProvider.GetRequiredService<OutboxProcessor>()
            .ProcessDueAsync(CancellationToken.None);
    }

    private sealed record ConfirmedBooking(
        long BookingId,
        long DriverId,
        long UserId,
        long ConfirmedMessageId);
}
