using Api.Domain;
using Api.Infrastructure;
using Api.Infrastructure.Outbox;
using Api.Modules.Booking;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using BookingEntity = Api.Domain.Booking;

namespace Api.Tests;

public class TelegramOpsAlertHandlerTests(
    TelegramOutboxApiFactory factory) : IClassFixture<TelegramOutboxApiFactory>, IAsyncLifetime
{
    private static readonly DateOnly TravelDate = new(2026, 10, 18);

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

    [Fact]
    public async Task ProcessDue_ShouldRenderEveryBookingAlertKind_ToConfiguredOpsChat()
    {
        var context = await CreateConfirmedBookingAsync();
        await WithDbAsync(async db =>
        {
            db.OutboxMessages.AddRange(
                OutboxMessage.Create(
                    OutboxMessageTypes.OpsAlert,
                    new { kind = OpsAlertKinds.BookingConfirmationEscalated, bookingId = context.BookingId }),
                OutboxMessage.Create(
                    OutboxMessageTypes.OpsAlert,
                    new { kind = OpsAlertKinds.BookingCancelledByTraveler, bookingId = context.BookingId }),
                OutboxMessage.Create(
                    OutboxMessageTypes.OpsAlert,
                    new { kind = OpsAlertKinds.BookingCancelledByDriver, bookingId = context.BookingId }),
                OutboxMessage.Create(
                    OutboxMessageTypes.OpsAlert,
                    new
                    {
                        kind = OpsAlertKinds.BookingDeclined,
                        bookingId = context.BookingId,
                        offerId = context.OfferId,
                    }),
                OutboxMessage.Create(
                    OutboxMessageTypes.OpsAlert,
                    new { kind = OpsAlertKinds.BookingExpired, bookingId = context.BookingId }),
                OutboxMessage.Create(
                    OutboxMessageTypes.OpsAlert,
                    new
                    {
                        kind = OpsAlertKinds.BookingExpired,
                        bookingId = context.BookingId,
                        offerId = context.OfferId,
                    }),
                OutboxMessage.Create(
                    OutboxMessageTypes.OpsAlert,
                    new
                    {
                        kind = OpsAlertKinds.CrossDateOffersSuperseded,
                        bookingId = context.BookingId,
                        offerId = context.OfferId,
                    }));
            await db.SaveChangesAsync();
            return 0;
        });

        (await ProcessDueAsync()).Should().Be(7);

        var deliveries = factory.Telegram.Deliveries.ToList();
        deliveries.Should().HaveCount(7);
        deliveries.Should().OnlyContain(delivery =>
            delivery.Message.ChatId == TelegramOutboxApiFactory.OpsChatId
            && delivery.Message.Buttons.Count == 0);
        var texts = deliveries.Select(delivery => delivery.Message.Text).ToList();
        texts[0].Should().Contain("Confirmation overdue");
        texts[1].Should().Contain("Traveler cancelled");
        texts[2].Should().Contain("Driver-side cancellation by Ops &amp; Driver");
        texts[3].Should().Contain("Direct dispatch declined by Ops &amp; Driver");
        texts[4].Should().Contain("Confirmation window expired");
        texts[5].Should().Contain("All dispatch offers were declined; last response by Ops &amp; Driver");
        texts[6].Should().Contain("Pending offer withdrawn by Ops &amp; Driver");
        deliveries.Should().OnlyContain(delivery =>
            delivery.Message.Text.Contains(context.PublicCode, StringComparison.Ordinal)
            && delivery.Message.Text.Contains("Ops &lt; Route", StringComparison.Ordinal)
            && delivery.Message.Text.Contains("2026-10-18 09:45", StringComparison.Ordinal));

        (await WithDbAsync(db => db.OutboxMessages.CountAsync(message =>
            message.Type == OutboxMessageTypes.OpsAlert && message.ProcessedAtUtc != null)))
            .Should().Be(7);
    }

    private async Task<(long BookingId, long OfferId, string PublicCode)> CreateConfirmedBookingAsync()
    {
        var routeId = await WithDbAsync(async db =>
        {
            var suffix = Guid.NewGuid().ToString("n");
            var place = new Place
            {
                Slug = $"ops-place-{suffix}",
                NameEn = "Ops Place",
                Region = "Test",
            };
            db.Places.Add(place);
            await db.SaveChangesAsync();
            var route = new RouteProduct
            {
                Slug = $"ops-route-{suffix}",
                TitleEn = "Ops < Route",
                SummaryEn = "Synthetic operations alert route.",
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
                DisplayName = "Ops & Driver",
                Photo = "drivers/ops-alert-test.webp",
                Status = DriverStatus.Active,
                TelegramChatId = 88123,
            };
            db.Drivers.Add(driver);
            await db.SaveChangesAsync();
            return driver.Id;
        });

        var booking = new BookingEntity
        {
            RouteProductId = routeId,
            VehicleClassId = 1,
            TravelDate = TravelDate,
            PickupTime = new TimeOnly(9, 45),
            PickupText = "Test pickup",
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
        var offerId = await WithDbAsync(async db =>
        {
            var offer = new BookingDispatchOffer { BookingId = bookingId, DriverId = driverId };
            db.BookingDispatchOffers.Add(offer);
            await db.SaveChangesAsync();
            return offer.Id;
        });
        (await WithMachineAsync(machine => machine.ConfirmOfferAsync(offerId)))
            .Should().Be(OfferActionResult.Confirmed);

        await WithDbAsync(async db =>
        {
            await db.OutboxMessages.ExecuteDeleteAsync();
            return 0;
        });
        return (bookingId, offerId, booking.PublicCode);
    }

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
}
