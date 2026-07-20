using System.Text.Json;
using Api.Domain;
using Api.Infrastructure;
using Api.Infrastructure.Outbox;
using Api.Modules.Booking;
using Api.Modules.Payments;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using BookingEntity = Api.Domain.Booking;

namespace Api.Tests;

public sealed class PaymentFlowTests(
    PaymentFlowApiFactory factory) : IClassFixture<PaymentFlowApiFactory>
{
    private const int AmountTetri = 15_000;

    [Fact]
    public async Task Capture_ShouldQueueAndDeliverExactlyOneReceipt()
    {
        factory.Gateway.Reset();
        factory.Emails.Reset();
        var seeded = await SeedOnlineBookingAsync(BookingStatus.PendingConfirmation, withOffer: true);

        (await WithMachineAsync(machine =>
            machine.ConfirmOfferAsync(seeded.OfferId!.Value)))
            .Should().Be(OfferActionResult.Confirmed);
        await ProcessOutboxAsync();

        long captureMessageId = 0;
        await WithDbAsync(async db =>
        {
            (await db.Payments.SingleAsync(row => row.Id == seeded.PaymentId))
                .Status.Should().Be(PaymentStatus.Captured);
            var receipt = await db.OutboxMessages.SingleAsync(row =>
                row.Type == OutboxMessageTypes.EmailPaymentReceipt
                && EF.Functions.JsonContains(
                    row.PayloadJson,
                    $$"""{"bookingId":{{seeded.BookingId}}}"""));
            using var payload = JsonDocument.Parse(receipt.PayloadJson);
            payload.RootElement.EnumerateObject().Select(property => property.Name)
                .Should().Equal("bookingId");
            captureMessageId = (await CaptureMessageAsync(db, seeded.BookingId)).Id;
            return 0;
        });

        await ProcessOutboxAsync();

        var receiptEmail = factory.Emails.Messages
            .Where(message => message.BookingId == seeded.BookingId
                && message.Template == OutboxMessageTypes.EmailPaymentReceipt)
            .Should().ContainSingle().Which;
        receiptEmail.HtmlBody.Should().Contain("Test Seller LLC");
        receiptEmail.HtmlBody.Should().Contain("150.00 GEL");

        await WithDbAsync(async db =>
        {
            var capture = await db.OutboxMessages.SingleAsync(row => row.Id == captureMessageId);
            capture.ProcessedAtUtc = null;
            capture.NextAttemptAtUtc = DateTime.UtcNow.AddSeconds(-1);
            await db.SaveChangesAsync();
            return 0;
        });
        await ProcessOutboxAsync();

        await WithDbAsync(async db =>
        {
            var receiptCount = await db.OutboxMessages.CountAsync(row =>
                row.Type == OutboxMessageTypes.EmailPaymentReceipt
                && EF.Functions.JsonContains(
                    row.PayloadJson,
                    $$"""{"bookingId":{{seeded.BookingId}}}"""));
            receiptCount.Should().Be(1);
            return 0;
        });
        factory.Emails.Messages.Count(message =>
                message.BookingId == seeded.BookingId
                && message.Template == OutboxMessageTypes.EmailPaymentReceipt)
            .Should().Be(1);
    }

    [Fact]
    public async Task LateAuthorizedCallback_ShouldReverseOnce_AndNeverResurrectBooking()
    {
        factory.Gateway.Reset();
        var seeded = await SeedOnlineBookingAsync(BookingStatus.PendingPayment, withOffer: false);
        await WithMachineAsync(machine => machine.AbandonAsync(seeded.BookingId));

        var rawCallback = JsonSerializer.Serialize(
            new { paymentId = seeded.PaymentId, amountTetri = AmountTetri });
        await WithCallbackIngressAsync(service =>
            service.AcceptAsync(rawCallback));
        await ProcessOutboxAsync();

        var paymentEventId = await WithDbAsync(async db =>
            (await db.PaymentEvents.SingleAsync(row => row.RawPayloadJson == rawCallback)).Id);
        await WithDbAsync(async db =>
        {
            db.OutboxMessages.Add(OutboxMessage.Create(
                OutboxMessageTypes.PaymentInitiateRefund,
                new { paymentEventId }));
            await db.SaveChangesAsync();
            return 0;
        });

        await ProcessOutboxAsync();

        await WithDbAsync(async db =>
        {
            (await db.Bookings.SingleAsync(row => row.Id == seeded.BookingId))
                .Status.Should().Be(BookingStatus.Abandoned);
            (await db.Payments.SingleAsync(row => row.Id == seeded.PaymentId))
                .Status.Should().Be(PaymentStatus.Voided);
            var refund = await db.Refunds.SingleAsync(
                row => row.SourceKey == $"payment-event:{paymentEventId}");
            refund.Status.Should().Be(RefundStatus.Succeeded);
            refund.AmountTetri.Should().Be(AmountTetri);
            return 0;
        });
        factory.Gateway.RefundCalls.Should().Be(1);
    }

    [Fact]
    public async Task Capture_ShouldVoidAuthorization_AfterRetryLimit()
    {
        factory.Gateway.Reset();
        factory.Gateway.FailCapture = true;
        var seeded = await SeedOnlineBookingAsync(BookingStatus.PendingConfirmation, withOffer: true);
        (await WithMachineAsync(machine =>
            machine.ConfirmOfferAsync(seeded.OfferId!.Value)))
            .Should().Be(OfferActionResult.Confirmed);

        await ProcessOutboxAsync();
        await MakeCaptureDueAsync(seeded.BookingId);
        await ProcessOutboxAsync();
        await ProcessOutboxAsync();

        await WithDbAsync(async db =>
        {
            (await db.Bookings.SingleAsync(row => row.Id == seeded.BookingId))
                .Status.Should().Be(BookingStatus.Confirmed);
            (await db.Payments.SingleAsync(row => row.Id == seeded.PaymentId))
                .Status.Should().Be(PaymentStatus.Voided);
            var capture = await CaptureMessageAsync(db, seeded.BookingId);
            capture.Attempts.Should().Be(2);
            capture.ProcessedAtUtc.Should().BeNull();
            (await db.Refunds.SingleAsync(
                row => row.SourceKey == $"capture-message:{capture.Id}"))
                .Status.Should().Be(RefundStatus.Succeeded);
            return 0;
        });
        factory.Gateway.CaptureCalls.Should().Be(2);
        factory.Gateway.RefundCalls.Should().Be(1);
    }

    [Fact]
    public async Task DriverDecline_ShouldAutomaticallyVoidFullAuthorization()
    {
        factory.Gateway.Reset();
        var seeded = await SeedOnlineBookingAsync(BookingStatus.PendingConfirmation, withOffer: true);

        (await WithMachineAsync(machine =>
            machine.DeclineOfferAsync(seeded.OfferId!.Value)))
            .Should().Be(OfferActionResult.Declined);
        await ProcessOutboxAsync();

        await WithDbAsync(async db =>
        {
            (await db.Bookings.SingleAsync(row => row.Id == seeded.BookingId))
                .Status.Should().Be(BookingStatus.Declined);
            (await db.Payments.SingleAsync(row => row.Id == seeded.PaymentId))
                .Status.Should().Be(PaymentStatus.Voided);
            (await db.Refunds.SingleAsync(row => row.SourceKey == $"booking:{seeded.BookingId}"))
                .AmountTetri.Should().Be(AmountTetri);
            return 0;
        });
    }

    [Fact]
    public async Task CancellationBeforeCaptureDelivery_ShouldVoidWithoutCapturing()
    {
        factory.Gateway.Reset();
        var seeded = await SeedOnlineBookingAsync(BookingStatus.PendingConfirmation, withOffer: true);
        (await WithMachineAsync(machine =>
            machine.ConfirmOfferAsync(seeded.OfferId!.Value)))
            .Should().Be(OfferActionResult.Confirmed);
        (await WithMachineAsync(machine =>
            machine.CancelByDriverAsync(seeded.BookingId, BookingActor.ForAdmin(7))))
            .Should().Be(BookingCancelOutcome.Cancelled);

        await ProcessOutboxAsync();

        await WithDbAsync(async db =>
        {
            (await db.Bookings.SingleAsync(row => row.Id == seeded.BookingId))
                .Status.Should().Be(BookingStatus.CancelledByDriver);
            (await db.Payments.SingleAsync(row => row.Id == seeded.PaymentId))
                .Status.Should().Be(PaymentStatus.Voided);
            return 0;
        });
        factory.Gateway.CaptureCalls.Should().Be(0);
        factory.Gateway.RefundCalls.Should().Be(1);
    }

    [Fact]
    public async Task RefundRedelivery_ShouldVerifyProviderStatus_WithoutRepeatingReverse()
    {
        factory.Gateway.Reset();
        factory.Gateway.LoseRefundResponseOnce = true;
        var seeded = await SeedOnlineBookingAsync(BookingStatus.PendingConfirmation, withOffer: true);

        (await WithMachineAsync(machine => machine.DeclineOfferAsync(seeded.OfferId!.Value)))
            .Should().Be(OfferActionResult.Declined);
        await ProcessOutboxAsync();

        await WithDbAsync(async db =>
        {
            var message = await RefundMessageAsync(db, seeded.BookingId);
            message.Attempts.Should().Be(1);
            message.ProcessedAtUtc.Should().BeNull();
            message.NextAttemptAtUtc = DateTime.UtcNow.AddSeconds(-1);
            (await db.Refunds.SingleAsync(row => row.PaymentId == seeded.PaymentId))
                .Status.Should().Be(RefundStatus.Initiated);
            await db.SaveChangesAsync();
            return 0;
        });

        await ProcessOutboxAsync();

        await WithDbAsync(async db =>
        {
            (await db.Refunds.SingleAsync(row => row.PaymentId == seeded.PaymentId))
                .Status.Should().Be(RefundStatus.Succeeded);
            (await db.Payments.SingleAsync(row => row.Id == seeded.PaymentId))
                .Status.Should().Be(PaymentStatus.Voided);
            return 0;
        });
        factory.Gateway.RefundCalls.Should().Be(1);
        factory.Gateway.RefundStatusCalls.Should().Be(2);
    }

    [Fact]
    public async Task ConfirmationExpiry_ShouldAutomaticallyVoidFullAuthorization()
    {
        factory.Gateway.Reset();
        var seeded = await SeedOnlineBookingAsync(BookingStatus.PendingConfirmation, withOffer: true);

        (await WithMachineAsync(machine => machine.ExpireAsync(seeded.BookingId))).Should().BeTrue();
        await ProcessOutboxAsync();

        await WithDbAsync(async db =>
        {
            (await db.Bookings.SingleAsync(row => row.Id == seeded.BookingId))
                .Status.Should().Be(BookingStatus.Expired);
            (await db.Refunds.SingleAsync(row => row.PaymentId == seeded.PaymentId))
                .AmountTetri.Should().Be(AmountTetri);
            (await db.Payments.SingleAsync(row => row.Id == seeded.PaymentId))
                .Status.Should().Be(PaymentStatus.Voided);
            return 0;
        });
    }

    [Fact]
    public async Task TravelerCancellationBetweenTwentyFourAndFortyEightHours_ShouldRefundHalf()
    {
        factory.Gateway.Reset();
        var seeded = await SeedOnlineBookingAsync(
            BookingStatus.PendingConfirmation,
            withOffer: true,
            pickupNotice: TimeSpan.FromHours(36));
        (await WithMachineAsync(machine => machine.ConfirmOfferAsync(seeded.OfferId!.Value)))
            .Should().Be(OfferActionResult.Confirmed);
        await ProcessOutboxAsync();

        var cancellation = await WithMachineAsync(machine => machine.CancelByTravelerAsync(
            seeded.BookingId,
            BookingActor.Traveler));
        cancellation.RefundTetri.Should().Be(AmountTetri / 2);
        await ProcessOutboxAsync();

        await WithDbAsync(async db =>
        {
            (await db.Refunds.SingleAsync(row => row.PaymentId == seeded.PaymentId))
                .Should().Match<Refund>(row =>
                    row.AmountTetri == AmountTetri / 2
                    && row.Status == RefundStatus.Succeeded);
            (await db.Payments.SingleAsync(row => row.Id == seeded.PaymentId))
                .Status.Should().Be(PaymentStatus.Captured);
            return 0;
        });
    }

    [Fact]
    public async Task TravelerCancellationBeforeConfirmation_ShouldVoidFullAuthorization()
    {
        factory.Gateway.Reset();
        var seeded = await SeedOnlineBookingAsync(BookingStatus.PendingConfirmation, withOffer: true);

        var cancellation = await WithMachineAsync(machine => machine.CancelByTravelerAsync(
            seeded.BookingId,
            BookingActor.Traveler));
        cancellation.RefundTetri.Should().Be(AmountTetri);
        await ProcessOutboxAsync();

        await WithDbAsync(async db =>
        {
            (await db.Refunds.SingleAsync(row => row.PaymentId == seeded.PaymentId))
                .AmountTetri.Should().Be(AmountTetri);
            (await db.Payments.SingleAsync(row => row.Id == seeded.PaymentId))
                .Status.Should().Be(PaymentStatus.Voided);
            return 0;
        });
    }

    private async Task<SeededPaymentBooking> SeedOnlineBookingAsync(
        BookingStatus status,
        bool withOffer,
        TimeSpan? pickupNotice = null)
    {
        var suffix = Guid.NewGuid().ToString("n");
        var ids = await WithDbAsync(async db =>
        {
            var place = new Place
            {
                Slug = $"payment-flow-place-{suffix}",
                NameEn = "Payment Flow Test Place",
                Region = "Test",
            };
            var route = new RouteProduct
            {
                Slug = $"payment-flow-route-{suffix}",
                TitleEn = "Payment Flow Test Route",
                SummaryEn = "Synthetic route for payment flow tests.",
                Type = RouteType.Transfer,
                DurationHours = 1,
                DeparturePlace = place,
                Published = true,
            };
            var driver = new Driver
            {
                DisplayName = $"Payment Driver {suffix[..8]}",
                Photo = "drivers/payment-flow-test.webp",
                Status = DriverStatus.Active,
            };
            db.AddRange(route, driver);
            await db.SaveChangesAsync();
            db.Vehicles.Add(new Vehicle
            {
                DriverId = driver.Id,
                VehicleClassId = 1,
                Make = "Test",
                Model = "Payment",
                Year = 2025,
                Plate = $"PF{driver.Id}",
                Seats = 4,
            });
            await db.SaveChangesAsync();
            return (RouteId: route.Id, DriverId: driver.Id);
        });

        var pickupUtc = DateTime.UtcNow.Add(pickupNotice ?? TimeSpan.FromDays(20));
        var pickupLocal = TimeZoneInfo.ConvertTimeFromUtc(pickupUtc, TbilisiTime.Zone);
        var priceSnapshot = BookingPriceSnapshot.Calculate(
            new RoutePriceSnapshot(
                $"payment-flow-route-{suffix}",
                "Payment Flow Test Route",
                AmountTetri),
            new VehicleClassPriceSnapshot("sedan", "Sedan"),
            []);
        var booking = new BookingEntity
        {
            RouteProductId = ids.RouteId,
            VehicleClassId = 1,
            PickupText = "Payment flow pickup",
            Pax = 2,
            ContactName = "Payment Test Traveler",
            ContactEmail = $"payment-{suffix}@example.test",
            ContactPhone = "+995 000 000 000",
            Status = status,
            Source = BookingSource.Web,
            PaymentMethod = PaymentMethod.Online,
            DispatchMode = DispatchMode.Direct,
            RequestedDriverId = ids.DriverId,
            PriceSnapshotJson = priceSnapshot.ToJson(),
            TotalTetri = priceSnapshot.TotalTetri,
        };
        booking.SetPickup(
            DateOnly.FromDateTime(pickupLocal),
            TimeOnly.FromDateTime(pickupLocal));
        var created = await WithMachineAsync(machine =>
            machine.CreateAsync(booking, BookingActor.Traveler));

        var paymentId = await WithDbAsync(async db =>
        {
            var payment = new Payment
            {
                BookingId = created.Id,
                Provider = PaymentProviderNames.Fake,
                ProviderReference = "temporary",
                AmountTetri = AmountTetri,
                Status = status == BookingStatus.PendingPayment
                    ? PaymentStatus.Pending
                    : PaymentStatus.Authorized,
                AuthorizedAtUtc = status == BookingStatus.PendingPayment
                    ? null
                    : DateTime.UtcNow,
            };
            db.Payments.Add(payment);
            await db.SaveChangesAsync();
            payment.ProviderReference = $"fake-p{payment.Id}";
            await db.SaveChangesAsync();
            return payment.Id;
        });

        long? offerId = null;
        if (withOffer)
        {
            offerId = await WithDbAsync(async db =>
            {
                var offer = new BookingDispatchOffer
                {
                    BookingId = created.Id,
                    DriverId = ids.DriverId,
                    Status = DispatchOfferStatus.Pending,
                    SentAtUtc = DateTime.UtcNow,
                };
                db.BookingDispatchOffers.Add(offer);
                await db.SaveChangesAsync();
                return offer.Id;
            });
        }

        return new SeededPaymentBooking(created.Id, paymentId, offerId);
    }

    private async Task MakeCaptureDueAsync(long bookingId) => await WithDbAsync(async db =>
    {
        var message = await CaptureMessageAsync(db, bookingId);
        message.NextAttemptAtUtc = DateTime.UtcNow.AddSeconds(-1);
        await db.SaveChangesAsync();
        return 0;
    });

    private static async Task<OutboxMessage> CaptureMessageAsync(AppDbContext db, long bookingId)
    {
        var messages = await db.OutboxMessages
            .Where(row => row.Type == OutboxMessageTypes.PaymentCapture)
            .ToListAsync();
        return messages.Single(row =>
        {
            using var payload = JsonDocument.Parse(row.PayloadJson);
            return payload.RootElement.GetProperty("bookingId").GetInt64() == bookingId;
        });
    }

    private static async Task<OutboxMessage> RefundMessageAsync(AppDbContext db, long bookingId)
    {
        var messages = await db.OutboxMessages
            .Where(row => row.Type == OutboxMessageTypes.PaymentInitiateRefund)
            .ToListAsync();
        return messages.Single(row =>
        {
            using var payload = JsonDocument.Parse(row.PayloadJson);
            return payload.RootElement.TryGetProperty("bookingId", out var value)
                && value.GetInt64() == bookingId;
        });
    }

    private async Task ProcessOutboxAsync()
    {
        await using var scope = factory.Services.CreateAsyncScope();
        await scope.ServiceProvider.GetRequiredService<OutboxProcessor>()
            .ProcessDueAsync(CancellationToken.None);
    }

    private async Task<T> WithDbAsync<T>(Func<AppDbContext, Task<T>> action)
    {
        await using var scope = factory.Services.CreateAsyncScope();
        return await action(scope.ServiceProvider.GetRequiredService<AppDbContext>());
    }

    private async Task<T> WithMachineAsync<T>(Func<IBookingStateMachine, Task<T>> action)
    {
        await using var scope = factory.Services.CreateAsyncScope();
        return await action(scope.ServiceProvider.GetRequiredService<IBookingStateMachine>());
    }

    private async Task<T> WithCallbackIngressAsync<T>(
        Func<PaymentCallbackIngressService, Task<T>> action)
    {
        await using var scope = factory.Services.CreateAsyncScope();
        return await action(scope.ServiceProvider.GetRequiredService<PaymentCallbackIngressService>());
    }

    private sealed record SeededPaymentBooking(long BookingId, long PaymentId, long? OfferId);
}
