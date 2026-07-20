using System.Text.Json;
using Api.Domain;
using Api.Infrastructure;
using Api.Infrastructure.Outbox;
using Api.Modules.Booking;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using BookingEntity = Api.Domain.Booking;

namespace Api.Tests;

public class BookingSweepServiceTests(SweepApiFactory factory) : IClassFixture<SweepApiFactory>
{
    private async Task<T> WithDbAsync<T>(Func<AppDbContext, Task<T>> action)
    {
        using var scope = factory.Services.CreateScope();
        return await action(scope.ServiceProvider.GetRequiredService<AppDbContext>());
    }

    private async Task<T> WithSweepAsync<T>(Func<IBookingSweepService, Task<T>> action)
    {
        using var scope = factory.Services.CreateScope();
        return await action(scope.ServiceProvider.GetRequiredService<IBookingSweepService>());
    }

    private async Task<T> WithRetentionAsync<T>(Func<IOutboxRetentionSweep, Task<T>> action)
    {
        using var scope = factory.Services.CreateScope();
        return await action(scope.ServiceProvider.GetRequiredService<IOutboxRetentionSweep>());
    }

    private async Task<(long BookingId, long OfferId)> CreatePendingBookingAsync(
        DateTime? pickupAtUtc = null,
        bool telegramDelivered = false,
        BookingStatus status = BookingStatus.PendingConfirmation)
    {
        var suffix = Guid.NewGuid().ToString("n");
        var (routeId, driverId) = await WithDbAsync(async db =>
        {
            var place = new Place
            {
                Slug = $"sweep-place-{suffix}",
                NameEn = "Sweep Test Place",
                Region = "Test",
            };
            db.Places.Add(place);
            await db.SaveChangesAsync();

            var route = new RouteProduct
            {
                Slug = $"sweep-route-{suffix}",
                TitleEn = "Sweep Test Route",
                SummaryEn = "Synthetic route for timer tests.",
                Type = RouteType.Transfer,
                DurationHours = 2,
                DeparturePlaceId = place.Id,
                Published = true,
            };
            var driver = new Driver
            {
                DisplayName = $"Sweep Driver {suffix[..8]}",
                Photo = "drivers/sweep-test.webp",
                Status = DriverStatus.Active,
                TelegramChatId = Random.Shared.NextInt64(1_000_000, 9_000_000),
            };
            db.AddRange(route, driver);
            await db.SaveChangesAsync();
            db.Vehicles.Add(new Vehicle
            {
                DriverId = driver.Id,
                VehicleClassId = 1,
                Make = "Test",
                Model = "Vehicle",
                Year = 2025,
                Plate = $"SW{driver.Id}",
                Seats = 4,
            });
            await db.SaveChangesAsync();
            return (route.Id, driver.Id);
        });

        var pickupUtc = pickupAtUtc ?? DateTime.UtcNow.AddDays(10);
        var pickupLocal = TimeZoneInfo.ConvertTimeFromUtc(
            DateTime.SpecifyKind(pickupUtc, DateTimeKind.Utc), TbilisiTime.Zone);
        var booking = new BookingEntity
        {
            RouteProductId = routeId,
            VehicleClassId = 1,
            TravelDate = DateOnly.FromDateTime(pickupLocal),
            PickupTime = TimeOnly.FromDateTime(pickupLocal),
            PickupText = "Sweep pickup",
            Pax = 2,
            ContactName = "Sweep Traveler",
            ContactEmail = "sweep@example.test",
            ContactPhone = "+995 000 000 000",
            Status = status,
            Source = BookingSource.Web,
            PaymentMethod = status == BookingStatus.PendingPayment
                ? PaymentMethod.Online
                : PaymentMethod.Offline,
            DispatchMode = DispatchMode.Direct,
            PriceSnapshotJson = """{"totalTetri":25000}""",
            TotalTetri = 25000,
        };

        long bookingId;
        using (var scope = factory.Services.CreateScope())
        {
            var machine = scope.ServiceProvider.GetRequiredService<IBookingStateMachine>();
            bookingId = (await machine.CreateAsync(booking, BookingActor.Traveler)).Id;
        }

        if (status == BookingStatus.PendingPayment)
        {
            return (bookingId, 0);
        }

        var offerId = await WithDbAsync(async db =>
        {
            var offer = new BookingDispatchOffer
            {
                BookingId = bookingId,
                DriverId = driverId,
                SentAtUtc = DateTime.UtcNow,
                TelegramMessageId = telegramDelivered ? 12345 : null,
            };
            db.BookingDispatchOffers.Add(offer);
            await db.SaveChangesAsync();
            return offer.Id;
        });
        return (bookingId, offerId);
    }

    private async Task ConfirmAsync(long offerId)
    {
        using var scope = factory.Services.CreateScope();
        var result = await scope.ServiceProvider.GetRequiredService<IBookingStateMachine>()
            .ConfirmOfferAsync(offerId);
        result.Should().Be(OfferActionResult.Confirmed);
    }

    [Fact]
    public async Task DispatchReminderSweep_ShouldQueueOnce_WhenDeliveredOfferIsOneMinuteOld()
    {
        var item = await CreatePendingBookingAsync(telegramDelivered: true);
        await WithDbAsync(async db =>
        {
            var offer = await db.BookingDispatchOffers.SingleAsync(row => row.Id == item.OfferId);
            offer.SentAtUtc = DateTime.UtcNow.AddMinutes(-2);
            await db.SaveChangesAsync();
            return 0;
        });

        (await WithSweepAsync(sweep => sweep.SendDispatchRemindersAsync())).Should().Be(1);
        (await WithSweepAsync(sweep => sweep.SendDispatchRemindersAsync())).Should().Be(0);

        await WithDbAsync(async db =>
        {
            (await db.BookingDispatchOffers.SingleAsync(row => row.Id == item.OfferId))
                .RemindedAtUtc.Should().NotBeNull();
            var messages = await MessagesForIdAsync(
                db, OutboxMessageTypes.TelegramDispatchReminder, "offerId", item.OfferId);
            messages.Should().ContainSingle();
            return 0;
        });
    }

    [Fact]
    public async Task EscalationSweep_ShouldQueueOpsAlertOnce_WhenConfirmationIsTwoMinutesOld()
    {
        var item = await CreatePendingBookingAsync();
        await AgeStatusAsync(item.BookingId, TimeSpan.FromMinutes(3));

        (await WithSweepAsync(sweep => sweep.EscalatePendingConfirmationsAsync())).Should().Be(1);
        (await WithSweepAsync(sweep => sweep.EscalatePendingConfirmationsAsync())).Should().Be(0);

        await WithDbAsync(async db =>
        {
            (await db.Bookings.SingleAsync(row => row.Id == item.BookingId))
                .EscalatedAtUtc.Should().NotBeNull();
            var messages = await MessagesForIdAsync(
                db, OutboxMessageTypes.OpsAlert, "bookingId", item.BookingId);
            messages.Should().ContainSingle(message =>
                JsonDocument.Parse(message.PayloadJson).RootElement.GetProperty("kind").GetString()
                == OpsAlertKinds.BookingConfirmationEscalated);
            return 0;
        });
    }

    [Fact]
    public async Task ExpirySweep_ShouldExpireBookingOffersAndNotify_WhenWindowIsFiveMinutes()
    {
        var item = await CreatePendingBookingAsync(telegramDelivered: true);
        await AgeStatusAsync(item.BookingId, TimeSpan.FromMinutes(6));

        (await WithSweepAsync(sweep => sweep.ExpirePendingConfirmationsAsync())).Should().Be(1);
        (await WithSweepAsync(sweep => sweep.ExpirePendingConfirmationsAsync())).Should().Be(0);

        await WithDbAsync(async db =>
        {
            var booking = await db.Bookings.SingleAsync(row => row.Id == item.BookingId);
            booking.Status.Should().Be(BookingStatus.Expired);
            (await db.BookingDispatchOffers.SingleAsync(row => row.Id == item.OfferId))
                .Status.Should().Be(DispatchOfferStatus.Expired);
            (await db.BookingStateTransitions.SingleAsync(row =>
                row.BookingId == item.BookingId && row.ToStatus == BookingStatus.Expired))
                .ActorType.Should().Be(BookingActorType.System);
            (await MessagesForIdAsync(db, OutboxMessageTypes.EmailBookingExpired, "bookingId", item.BookingId))
                .Should().ContainSingle();
            (await MessagesForIdAsync(db, OutboxMessageTypes.OpsAlert, "bookingId", item.BookingId))
                .Should().ContainSingle(message =>
                    JsonDocument.Parse(message.PayloadJson).RootElement.GetProperty("kind").GetString()
                    == OpsAlertKinds.BookingExpired);
            (await MessagesForIdAsync(db, OutboxMessageTypes.TelegramOfferStatusChanged, "offerId", item.OfferId))
                .Should().ContainSingle();
            return 0;
        });
    }

    [Fact]
    public async Task PaymentAbandonSweep_ShouldCloseOnlyOnce_WhenCheckoutIsFiveMinutesOld()
    {
        var item = await CreatePendingBookingAsync(status: BookingStatus.PendingPayment);
        await AgeStatusAsync(item.BookingId, TimeSpan.FromMinutes(6));

        (await WithSweepAsync(sweep => sweep.AbandonPendingPaymentsAsync())).Should().Be(1);
        (await WithSweepAsync(sweep => sweep.AbandonPendingPaymentsAsync())).Should().Be(0);

        await WithDbAsync(async db =>
        {
            var booking = await db.Bookings.SingleAsync(row => row.Id == item.BookingId);
            booking.Status.Should().Be(BookingStatus.Abandoned);
            (await db.BookingStateTransitions.SingleAsync(row =>
                row.BookingId == item.BookingId && row.ToStatus == BookingStatus.Abandoned))
                .ActorType.Should().Be(BookingActorType.System);
            (await db.BookingDispatchOffers.AnyAsync(row => row.BookingId == item.BookingId))
                .Should().BeFalse();
            return 0;
        });
    }

    [Fact]
    public async Task TripReminderSweep_ShouldQueueTravelerAndDriverMessagesOnce()
    {
        var item = await CreatePendingBookingAsync(DateTime.UtcNow.AddHours(23));
        await ConfirmAsync(item.OfferId);

        (await WithSweepAsync(sweep => sweep.SendTripRemindersAsync())).Should().Be(1);
        (await WithSweepAsync(sweep => sweep.SendTripRemindersAsync())).Should().Be(0);

        await WithDbAsync(async db =>
        {
            (await db.Bookings.SingleAsync(row => row.Id == item.BookingId))
                .T24ReminderSentAtUtc.Should().NotBeNull();
            (await MessagesForIdAsync(db, OutboxMessageTypes.EmailTripReminder, "bookingId", item.BookingId))
                .Should().ContainSingle();
            (await MessagesForIdAsync(db, OutboxMessageTypes.TelegramTripReminder, "bookingId", item.BookingId))
                .Should().ContainSingle();
            return 0;
        });
    }

    [Fact]
    public async Task AutoCompleteSweep_ShouldUseStateMachine_WhenPickupWasTwentyFiveHoursAgo()
    {
        var item = await CreatePendingBookingAsync(DateTime.UtcNow.AddHours(-25));
        await ConfirmAsync(item.OfferId);

        (await WithSweepAsync(sweep => sweep.CompleteTripsAsync())).Should().Be(1);
        (await WithSweepAsync(sweep => sweep.CompleteTripsAsync())).Should().Be(0);

        await WithDbAsync(async db =>
        {
            (await db.Bookings.SingleAsync(row => row.Id == item.BookingId))
                .Status.Should().Be(BookingStatus.Completed);
            (await db.BookingStateTransitions.SingleAsync(row =>
                row.BookingId == item.BookingId && row.ToStatus == BookingStatus.Completed))
                .ActorType.Should().Be(BookingActorType.System);
            return 0;
        });
    }

    [Fact]
    public async Task RetentionSweep_ShouldDeleteOnlyProcessedMessagesOutsideRetentionWindow()
    {
        var ids = await WithDbAsync(async db =>
        {
            var oldProcessed = OutboxMessage.Create("test.old-processed", new { bookingId = 1 });
            oldProcessed.ProcessedAtUtc = DateTime.UtcNow.AddDays(-31);
            var recentProcessed = OutboxMessage.Create("test.recent-processed", new { bookingId = 2 });
            recentProcessed.ProcessedAtUtc = DateTime.UtcNow.AddDays(-29);
            var oldUnprocessed = OutboxMessage.Create("test.old-unprocessed", new { bookingId = 3 });
            oldUnprocessed.CreatedAtUtc = DateTime.UtcNow.AddDays(-31);
            db.OutboxMessages.AddRange(oldProcessed, recentProcessed, oldUnprocessed);
            await db.SaveChangesAsync();
            return (
                OldProcessed: oldProcessed.Id,
                RecentProcessed: recentProcessed.Id,
                OldUnprocessed: oldUnprocessed.Id);
        });

        (await WithRetentionAsync(sweep => sweep.PurgeProcessedAsync())).Should().BeGreaterThanOrEqualTo(1);

        await WithDbAsync(async db =>
        {
            (await db.OutboxMessages.AnyAsync(row => row.Id == ids.OldProcessed)).Should().BeFalse();
            (await db.OutboxMessages.AnyAsync(row => row.Id == ids.RecentProcessed)).Should().BeTrue();
            (await db.OutboxMessages.AnyAsync(row => row.Id == ids.OldUnprocessed)).Should().BeTrue();
            return 0;
        });
    }

    private Task AgeStatusAsync(long bookingId, TimeSpan age) => WithDbAsync(async db =>
    {
        var booking = await db.Bookings.SingleAsync(row => row.Id == bookingId);
        booking.StatusChangedAtUtc = DateTime.UtcNow.Subtract(age);
        await db.SaveChangesAsync();
        return 0;
    });

    private static async Task<List<OutboxMessage>> MessagesForIdAsync(
        AppDbContext db,
        string type,
        string property,
        long id)
    {
        var messages = await db.OutboxMessages.Where(message => message.Type == type).ToListAsync();
        return messages.Where(message =>
        {
            using var payload = JsonDocument.Parse(message.PayloadJson);
            return payload.RootElement.TryGetProperty(property, out var value)
                && value.TryGetInt64(out var payloadId)
                && payloadId == id;
        }).ToList();
    }
}
