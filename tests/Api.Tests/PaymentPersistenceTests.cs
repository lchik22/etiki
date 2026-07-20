using Api.Domain;
using Api.Infrastructure;
using Api.Modules.Booking;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace Api.Tests;

[Collection(PostgresCollection.Name)]
public sealed class PaymentPersistenceTests(PostgresApiFactory factory)
{
    [Fact]
    public async Task Refunds_ShouldRejectActiveTotalAbovePaymentAmount()
    {
        var paymentId = await CreatePaymentAsync(10_000);
        await AddRefundAsync(paymentId, 6_000, RefundStatus.Succeeded);

        var act = () => AddRefundAsync(paymentId, 4_001, RefundStatus.Initiated);

        var exception = await act.Should().ThrowAsync<DbUpdateException>();
        exception.Which.IsCheckViolation(Refund.TotalWithinPaymentConstraintName).Should().BeTrue();
    }

    [Fact]
    public async Task Refunds_ShouldAllowOnlyOneInitiatedRowPerPayment()
    {
        var paymentId = await CreatePaymentAsync(10_000);
        await AddRefundAsync(paymentId, 4_000, RefundStatus.Initiated);

        var act = () => AddRefundAsync(paymentId, 1_000, RefundStatus.Initiated);

        var exception = await act.Should().ThrowAsync<DbUpdateException>();
        exception.Which.IsUniqueViolation().Should().BeTrue();
    }

    [Fact]
    public async Task Refunds_ShouldExcludeProviderConfirmedFailuresFromActiveTotal()
    {
        var paymentId = await CreatePaymentAsync(10_000);
        await AddRefundAsync(paymentId, 8_000, RefundStatus.Failed);

        var refundId = await AddRefundAsync(paymentId, 10_000, RefundStatus.Initiated);

        refundId.Should().BePositive();
    }

    [Fact]
    public async Task Refunds_ShouldSerializeConcurrentAmountsAgainstOnePayment()
    {
        var paymentId = await CreatePaymentAsync(10_000);

        var outcomes = await Task.WhenAll(
            TryAddRefundAsync(paymentId, 6_000),
            TryAddRefundAsync(paymentId, 6_000));

        outcomes.Count(outcome => outcome == RefundWriteOutcome.Succeeded).Should().Be(1);
        outcomes.Count(outcome => outcome == RefundWriteOutcome.ExceededPayment).Should().Be(1);
    }

    [Fact]
    public async Task PaymentEvents_ShouldRetainMalformedCallbackBody()
    {
        var paymentId = await CreatePaymentAsync(10_000);
        const string rawPayload = "not-json with an invalid body";

        await using (var scope = factory.Services.CreateAsyncScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            db.PaymentEvents.Add(new PaymentEvent
            {
                PaymentId = paymentId,
                Provider = "fake",
                ProviderReference = $"fake-p{paymentId}",
                RawPayloadJson = rawPayload,
                Note = "invalid_payload",
            });
            await db.SaveChangesAsync();
        }

        await using (var scope = factory.Services.CreateAsyncScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            var paymentEvent = await db.PaymentEvents.SingleAsync(row => row.PaymentId == paymentId);
            paymentEvent.RawPayloadJson.Should().Be(rawPayload);
            paymentEvent.ResolvedStatus.Should().BeNull();
        }
    }

    [Fact]
    public async Task Payments_ShouldAllowOnlyOneRowPerBooking()
    {
        var paymentId = await CreatePaymentAsync(10_000);

        long bookingId;
        await using (var scope = factory.Services.CreateAsyncScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            bookingId = await db.Payments
                .Where(row => row.Id == paymentId)
                .Select(row => row.BookingId)
                .SingleAsync();
        }

        var act = async () =>
        {
            await using var scope = factory.Services.CreateAsyncScope();
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            db.Payments.Add(new Payment
            {
                BookingId = bookingId,
                Provider = "fake",
                AmountTetri = 10_000,
            });
            await db.SaveChangesAsync();
        };

        var exception = await act.Should().ThrowAsync<DbUpdateException>();
        exception.Which.IsUniqueViolation().Should().BeTrue();
    }

    private async Task<long> CreatePaymentAsync(int amountTetri)
    {
        var suffix = Guid.NewGuid().ToString("n");
        long routeId;
        await using (var scope = factory.Services.CreateAsyncScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            var place = new Place
            {
                Slug = $"payment-place-{suffix}",
                NameEn = "Payment Test Place",
                Region = "Test",
            };
            var route = new RouteProduct
            {
                Slug = $"payment-route-{suffix}",
                TitleEn = "Payment Test Route",
                SummaryEn = "A synthetic route for payment persistence tests.",
                Type = RouteType.Transfer,
                DurationHours = 1,
                DeparturePlace = place,
                Published = true,
            };
            db.RouteProducts.Add(route);
            await db.SaveChangesAsync();
            routeId = route.Id;
        }

        long bookingId;
        await using (var scope = factory.Services.CreateAsyncScope())
        {
            var stateMachine = scope.ServiceProvider.GetRequiredService<IBookingStateMachine>();
            var booking = new Booking
            {
                RouteProductId = routeId,
                VehicleClassId = 1,
                TravelDate = new DateOnly(2026, 10, 20),
                PickupTime = new TimeOnly(9, 0),
                PickupText = "Payment test pickup",
                Pax = 2,
                ContactName = "Payment Test Traveler",
                ContactEmail = "payment-traveler@example.test",
                ContactPhone = "+995 000 000 000",
                Status = BookingStatus.PendingPayment,
                Source = BookingSource.Web,
                PaymentMethod = PaymentMethod.Online,
                DispatchMode = DispatchMode.Broadcast,
                PriceSnapshotJson = $$"""{"totalTetri":{{amountTetri}}}""",
                TotalTetri = amountTetri,
            };
            bookingId = (await stateMachine.CreateAsync(booking, BookingActor.Traveler)).Id;
        }

        await using (var scope = factory.Services.CreateAsyncScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            var payment = new Payment
            {
                BookingId = bookingId,
                Provider = "fake",
                ProviderReference = $"fake-p{bookingId}",
                AmountTetri = amountTetri,
                Status = PaymentStatus.Pending,
            };
            db.Payments.Add(payment);
            await db.SaveChangesAsync();
            return payment.Id;
        }
    }

    private async Task<long> AddRefundAsync(long paymentId, int amountTetri, RefundStatus status)
    {
        await using var scope = factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var refund = new Refund
        {
            PaymentId = paymentId,
            SourceKey = $"persistence-test:{Guid.NewGuid():n}",
            AmountTetri = amountTetri,
            Reason = "persistence_test",
            Status = status,
        };
        db.Refunds.Add(refund);
        await db.SaveChangesAsync();
        return refund.Id;
    }

    private async Task<RefundWriteOutcome> TryAddRefundAsync(long paymentId, int amountTetri)
    {
        try
        {
            await AddRefundAsync(paymentId, amountTetri, RefundStatus.Succeeded);
            return RefundWriteOutcome.Succeeded;
        }
        catch (DbUpdateException exception)
            when (exception.IsCheckViolation(Refund.TotalWithinPaymentConstraintName))
        {
            return RefundWriteOutcome.ExceededPayment;
        }
    }

    private enum RefundWriteOutcome
    {
        Succeeded,
        ExceededPayment,
    }
}
