using Api.Domain;
using Api.Infrastructure;
using Api.Infrastructure.Outbox;
using Api.Modules.Booking;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using BookingEntity = Api.Domain.Booking;

namespace Api.Tests;

public class TelegramDispatchOfferHandlerTests(
    TelegramOutboxApiFactory factory) : IClassFixture<TelegramOutboxApiFactory>, IAsyncLifetime
{
    private static readonly DateOnly TravelDate = new(2026, 11, 14);
    private static long _nextChatId = 80000000;

    public async Task InitializeAsync()
    {
        factory.Telegram.Reset();
        await WithDbAsync(async db =>
        {
            await db.OutboxMessages.ExecuteDeleteAsync();
            return 0;
        });
    }

    public Task DisposeAsync() => Task.CompletedTask;

    private async Task<T> WithDbAsync<T>(Func<AppDbContext, Task<T>> action)
    {
        using var scope = factory.Services.CreateScope();
        return await action(scope.ServiceProvider.GetRequiredService<AppDbContext>());
    }

    private async Task<T> WithMachineAsync<T>(Func<IBookingStateMachine, Task<T>> action)
    {
        using var scope = factory.Services.CreateScope();
        return await action(scope.ServiceProvider.GetRequiredService<IBookingStateMachine>());
    }

    private async Task<int> ProcessDueAsync()
    {
        using var scope = factory.Services.CreateScope();
        return await scope.ServiceProvider.GetRequiredService<OutboxProcessor>()
            .ProcessDueAsync(CancellationToken.None);
    }

    private Task MakeDueAsync(long messageId) => WithDbAsync(async db =>
    {
        var message = await db.OutboxMessages.SingleAsync(row => row.Id == messageId);
        message.NextAttemptAtUtc = DateTime.UtcNow.AddMinutes(-1);
        await db.SaveChangesAsync();
        return 0;
    });

    private async Task<(long OfferId, long MessageId, string PublicCode, long ChatId)> CreateDispatchAsync(
        bool linkedTelegram = true)
    {
        var chatId = Interlocked.Increment(ref _nextChatId);
        var suffix = Guid.NewGuid().ToString("n");
        var routeId = await WithDbAsync(async db =>
        {
            var place = new Place
            {
                Slug = $"telegram-place-{suffix}",
                NameEn = "Test Place",
                Region = "Test",
            };
            db.Places.Add(place);
            await db.SaveChangesAsync();
            var route = new RouteProduct
            {
                Slug = $"telegram-route-{suffix}",
                TitleEn = "Tbilisi < Kazbegi",
                SummaryEn = "Synthetic Telegram handler route.",
                Type = RouteType.DayTrip,
                DurationHours = 8,
                DeparturePlaceId = place.Id,
                Published = true,
            };
            db.RouteProducts.Add(route);
            await db.SaveChangesAsync();
            return route.Id;
        });

        var driverId = await WithDbAsync(async db =>
        {
            var driver = new Driver
            {
                DisplayName = "Test Driver",
                Photo = "drivers/telegram-dispatch-test.webp",
                Status = DriverStatus.Active,
                TelegramChatId = linkedTelegram ? chatId : null,
            };
            db.Drivers.Add(driver);
            await db.SaveChangesAsync();
            db.Vehicles.Add(new Vehicle
            {
                DriverId = driver.Id,
                VehicleClassId = 1,
                Make = "Test",
                Model = "Vehicle",
                Year = 2025,
                Plate = $"TG{driver.Id}",
                Seats = 4,
            });
            await db.SaveChangesAsync();
            return driver.Id;
        });

        var booking = new BookingEntity
        {
            RouteProductId = routeId,
            VehicleClassId = 1,
            TravelDate = TravelDate,
            PickupTime = new TimeOnly(9, 30),
            PickupText = "Hotel & Lobby",
            Pax = 2,
            ContactName = "Test Traveler",
            ContactEmail = "traveler@example.test",
            ContactPhone = "+995 000 000 000",
            Status = BookingStatus.PendingConfirmation,
            Source = BookingSource.Web,
            PaymentMethod = PaymentMethod.Online,
            DispatchMode = DispatchMode.Direct,
            PriceSnapshotJson = """{"totalTetri":25000}""",
            TotalTetri = 25000,
        };
        var bookingId = (await WithMachineAsync(machine =>
            machine.CreateAsync(booking, BookingActor.Traveler))).Id;

        using (var scope = factory.Services.CreateScope())
        {
            var dispatch = scope.ServiceProvider.GetRequiredService<IBookingDispatchService>();
            (await dispatch.DispatchAsync(bookingId, driverId)).Outcome
                .Should().Be(BookingDispatchOutcome.Dispatched);
        }

        return await WithDbAsync(async db =>
        {
            await db.OutboxMessages
                .Where(message => message.Type != OutboxMessageTypes.TelegramDispatchOffer)
                .ExecuteDeleteAsync();
            var offer = await db.BookingDispatchOffers.SingleAsync(row => row.BookingId == bookingId);
            var message = await db.OutboxMessages.SingleAsync(row =>
                row.Type == OutboxMessageTypes.TelegramDispatchOffer);
            return (offer.Id, message.Id, booking.PublicCode, chatId);
        });
    }

    [Fact]
    public async Task ProcessDue_ShouldSendFreshRequestCard_AndPersistMessageId()
    {
        var dispatch = await CreateDispatchAsync();

        (await ProcessDueAsync()).Should().Be(1);

        factory.Telegram.Deliveries.Should().ContainSingle();
        var delivery = factory.Telegram.Deliveries.Single();
        delivery.Message.ChatId.Should().Be(dispatch.ChatId);
        delivery.Message.Text.Should().Contain(dispatch.PublicCode);
        delivery.Message.Text.Should().Contain("Tbilisi &lt; Kazbegi");
        delivery.Message.Text.Should().Contain("2026-11-14");
        delivery.Message.Text.Should().Contain("09:30 — Hotel &amp; Lobby");
        delivery.Message.Text.Should().Contain("მგზავრები:</b> 2");
        delivery.Message.Text.Should().Contain("კლასი:</b> Sedan");
        delivery.Message.Buttons.Select(button => button.CallbackData).Should().Equal(
            $"offer:{dispatch.OfferId}:confirm",
            $"offer:{dispatch.OfferId}:decline");

        await WithDbAsync(async db =>
        {
            var offer = await db.BookingDispatchOffers.SingleAsync(row => row.Id == dispatch.OfferId);
            offer.TelegramMessageId.Should().Be(delivery.MessageId);
            offer.Status.Should().Be(DispatchOfferStatus.Pending);
            (await db.OutboxMessages.SingleAsync(row => row.Id == dispatch.MessageId))
                .ProcessedAtUtc.Should().NotBeNull();
            return 0;
        });
    }

    [Fact]
    public async Task ProcessDue_ShouldSkipProvider_WhenMessageIdWasAlreadyPersisted()
    {
        var dispatch = await CreateDispatchAsync();
        await WithDbAsync(async db =>
        {
            var offer = await db.BookingDispatchOffers.SingleAsync(row => row.Id == dispatch.OfferId);
            offer.TelegramMessageId = 7654;
            await db.SaveChangesAsync();
            return 0;
        });

        await ProcessDueAsync();

        factory.Telegram.Calls.Should().Be(0);
        (await WithDbAsync(db => db.OutboxMessages.SingleAsync(row => row.Id == dispatch.MessageId)))
            .ProcessedAtUtc.Should().NotBeNull();
    }

    [Fact]
    public async Task ProcessDue_ShouldMarkSendFailedAtThreshold_ThenRecoverAutomatically()
    {
        var dispatch = await CreateDispatchAsync();
        factory.Telegram.FailNext(2);

        await ProcessDueAsync();
        (await WithDbAsync(db => db.BookingDispatchOffers.SingleAsync(row => row.Id == dispatch.OfferId)))
            .Status.Should().Be(DispatchOfferStatus.Pending);
        factory.Telegram.Deliveries.Should().BeEmpty();

        await MakeDueAsync(dispatch.MessageId);
        await ProcessDueAsync();
        (await WithDbAsync(db => db.BookingDispatchOffers.SingleAsync(row => row.Id == dispatch.OfferId)))
            .Status.Should().Be(DispatchOfferStatus.SendFailed);
        factory.Telegram.Deliveries.Should().BeEmpty(
            "the durable alert has been queued but the failed dispatch pass does not send it inline");

        (await ProcessDueAsync()).Should().Be(1);
        var alert = factory.Telegram.Deliveries.Should().ContainSingle().Which;
        alert.Message.ChatId.Should().Be(TelegramOutboxApiFactory.OpsChatId);
        alert.Message.Text.Should().Contain("Dispatch delivery failed repeatedly");
        alert.Message.Text.Should().Contain(dispatch.PublicCode);

        factory.Telegram.FailNext(0);
        await MakeDueAsync(dispatch.MessageId);
        await ProcessDueAsync();

        await WithDbAsync(async db =>
        {
            var offer = await db.BookingDispatchOffers.SingleAsync(row => row.Id == dispatch.OfferId);
            offer.Status.Should().Be(DispatchOfferStatus.Pending);
            offer.TelegramMessageId.Should().NotBeNull();
            (await db.OutboxMessages.SingleAsync(row => row.Id == dispatch.MessageId))
                .ProcessedAtUtc.Should().NotBeNull();
            return 0;
        });
        factory.Telegram.Deliveries.Should().HaveCount(2);
        factory.Telegram.Deliveries.Count(delivery =>
            delivery.Message.ChatId == TelegramOutboxApiFactory.OpsChatId).Should().Be(1,
                "the threshold alert is not repeated after recovery");
        factory.Telegram.Deliveries.Count(delivery => delivery.Message.ChatId == dispatch.ChatId)
            .Should().Be(1, "rejected attempts had no external effect");
    }

    [Fact]
    public async Task ProcessDue_ShouldRetryAmbiguousAcceptance_WithStableOfferCallbacks()
    {
        var dispatch = await CreateDispatchAsync();
        factory.Telegram.FailNext(1, afterEffect: true);

        await ProcessDueAsync();
        factory.Telegram.Deliveries.Should().ContainSingle("Telegram accepted before its response was lost");
        (await WithDbAsync(db => db.BookingDispatchOffers.SingleAsync(row => row.Id == dispatch.OfferId)))
            .TelegramMessageId.Should().BeNull();

        await MakeDueAsync(dispatch.MessageId);
        await ProcessDueAsync();

        var deliveries = factory.Telegram.Deliveries.ToList();
        deliveries.Should().HaveCount(2, "ambiguous delivery is retried instead of silently lost");
        deliveries.SelectMany(delivery => delivery.Message.Buttons)
            .Where(button => button.CallbackData.EndsWith(":confirm", StringComparison.Ordinal))
            .Select(button => button.CallbackData)
            .Should().OnlyContain(value => value == $"offer:{dispatch.OfferId}:confirm");
        (await WithDbAsync(db => db.BookingDispatchOffers.SingleAsync(row => row.Id == dispatch.OfferId)))
            .TelegramMessageId.Should().Be(deliveries[1].MessageId);
    }

    [Fact]
    public async Task ProcessDue_ShouldMarkUnlinkedDriverSendFailed_WithoutCallingProvider()
    {
        var dispatch = await CreateDispatchAsync(linkedTelegram: false);

        await ProcessDueAsync();
        await MakeDueAsync(dispatch.MessageId);
        await ProcessDueAsync();

        factory.Telegram.Deliveries.Should().BeEmpty();
        (await WithDbAsync(db => db.BookingDispatchOffers.SingleAsync(row => row.Id == dispatch.OfferId)))
            .Status.Should().Be(DispatchOfferStatus.SendFailed);

        (await ProcessDueAsync()).Should().Be(1);
        var alert = factory.Telegram.Deliveries.Should().ContainSingle().Which;
        alert.Message.ChatId.Should().Be(TelegramOutboxApiFactory.OpsChatId);
        alert.Message.Text.Should().Contain("Dispatch delivery failed repeatedly");
        alert.Message.Text.Should().Contain(dispatch.PublicCode);
    }

    [Fact]
    public async Task ProcessDue_ShouldEditSupersededCard_AndRemoveActions()
    {
        var dispatch = await CreateDispatchAsync();
        await WithDbAsync(async db =>
        {
            var offer = await db.BookingDispatchOffers.SingleAsync(row => row.Id == dispatch.OfferId);
            offer.Status = DispatchOfferStatus.Superseded;
            offer.TelegramMessageId = 9876;
            var message = await db.OutboxMessages.SingleAsync(row => row.Id == dispatch.MessageId);
            message.Type = OutboxMessageTypes.TelegramOfferStatusChanged;
            await db.SaveChangesAsync();
            return 0;
        });

        await ProcessDueAsync();

        factory.Telegram.Deliveries.Should().BeEmpty();
        var edit = factory.Telegram.Edits.Should().ContainSingle().Which;
        edit.ChatId.Should().Be(dispatch.ChatId);
        edit.MessageId.Should().Be(9876);
        edit.Text.Should().Contain("შეკვეთა უკვე აღებულია");
        (await WithDbAsync(db => db.OutboxMessages.SingleAsync(row => row.Id == dispatch.MessageId)))
            .ProcessedAtUtc.Should().NotBeNull();
    }

    [Fact]
    public async Task ProcessDue_ShouldSendDispatchReminder_WithStableOfferActions()
    {
        var dispatch = await CreateDispatchAsync();
        await ProcessDueAsync();
        factory.Telegram.Reset();
        await WithDbAsync(async db =>
        {
            db.OutboxMessages.Add(OutboxMessage.Create(
                OutboxMessageTypes.TelegramDispatchReminder, new { offerId = dispatch.OfferId }));
            await db.SaveChangesAsync();
            return 0;
        });

        (await ProcessDueAsync()).Should().Be(1);

        var reminder = factory.Telegram.Deliveries.Should().ContainSingle().Which;
        reminder.Message.ChatId.Should().Be(dispatch.ChatId);
        reminder.Message.Text.Should().Contain("შეხსენება");
        reminder.Message.Text.Should().Contain(dispatch.PublicCode);
        reminder.Message.Buttons.Select(button => button.CallbackData).Should().Equal(
            $"offer:{dispatch.OfferId}:confirm",
            $"offer:{dispatch.OfferId}:decline");
    }

    [Fact]
    public async Task ProcessDue_ShouldSendTripReminder_ToConfirmedDriver()
    {
        var dispatch = await CreateDispatchAsync();
        await ProcessDueAsync();
        (await WithMachineAsync(machine => machine.ConfirmOfferAsync(dispatch.OfferId)))
            .Should().Be(OfferActionResult.Confirmed);
        factory.Telegram.Reset();
        await WithDbAsync(async db =>
        {
            await db.OutboxMessages.ExecuteDeleteAsync();
            var bookingId = await db.BookingDispatchOffers
                .Where(offer => offer.Id == dispatch.OfferId)
                .Select(offer => offer.BookingId)
                .SingleAsync();
            db.OutboxMessages.Add(OutboxMessage.Create(
                OutboxMessageTypes.TelegramTripReminder, new { bookingId }));
            await db.SaveChangesAsync();
            return 0;
        });

        (await ProcessDueAsync()).Should().Be(1);

        var reminder = factory.Telegram.Deliveries.Should().ContainSingle().Which;
        reminder.Message.ChatId.Should().Be(dispatch.ChatId);
        reminder.Message.Text.Should().Contain("მგზავრობის შეხსენება");
        reminder.Message.Text.Should().Contain(dispatch.PublicCode);
        reminder.Message.Buttons.Should().BeEmpty();
    }
}
