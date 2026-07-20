using System.Collections.Concurrent;
using System.Text.Json;
using Api.Domain;
using Api.Infrastructure;
using Api.Infrastructure.Outbox;
using Api.Modules.Booking;
using Api.Modules.Notifications;
using Api.Modules.Payments;
using FluentAssertions;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.TestHost;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using BookingEntity = Api.Domain.Booking;

namespace Api.Tests;

public sealed class PaymentReconciliationApiFactory : PostgresApiFactory
{
    public ReconciliationPaymentGateway Gateway { get; } = new();

    public PaymentReconciliationOpsAlerter Ops { get; } = new();

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        base.ConfigureWebHost(builder);
        builder.ConfigureTestServices(services =>
        {
            services.RemoveAll<IPaymentGateway>();
            services.AddSingleton<IPaymentGateway>(Gateway);
            services.RemoveAll<IOpsAlerter>();
            services.AddSingleton<IOpsAlerter>(Ops);
        });
    }
}

public sealed class ReconciliationPaymentGateway : IPaymentGateway
{
    private readonly ConcurrentDictionary<string, PaymentGatewayStatus> _statuses = new();

    public string Provider => PaymentProviderNames.Fake;

    public void Reset() => _statuses.Clear();

    public void SetStatus(PaymentGatewayStatus status) =>
        _statuses[status.ProviderReference] = status;

    public Task<PaymentGatewayStatus> GetStatusAsync(
        string providerReference,
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        return Task.FromResult(_statuses.TryGetValue(providerReference, out var status)
            ? status
            : throw new PaymentGatewayOrderNotFoundException(providerReference));
    }

    public Task<PaymentCheckoutSession> CreateAsync(
        CreatePaymentGatewayRequest request,
        CancellationToken cancellationToken = default) =>
        throw new NotSupportedException();

    public Task<PaymentCallbackResolution> ResolveCallbackAsync(
        string rawPayload,
        CancellationToken cancellationToken = default) =>
        throw new NotSupportedException();

    public Task<PaymentCaptureResult> CaptureAsync(
        CapturePaymentGatewayRequest request,
        CancellationToken cancellationToken = default) =>
        throw new NotSupportedException();

    public Task<PaymentRefundResult> RefundAsync(
        RefundPaymentGatewayRequest request,
        CancellationToken cancellationToken = default) =>
        throw new NotSupportedException();

    public Task<PaymentRefundResult> GetRefundStatusAsync(
        PaymentRefundStatusRequest request,
        CancellationToken cancellationToken = default) =>
        throw new NotSupportedException();
}

public sealed class PaymentReconciliationOpsAlerter : IOpsAlerter
{
    private readonly ConcurrentQueue<string> _messages = new();

    public IReadOnlyCollection<string> Messages => _messages;

    public void Reset() => _messages.Clear();

    public Task AlertAsync(string message, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        _messages.Enqueue(message);
        return Task.CompletedTask;
    }
}

public sealed class PaymentReconciliationTests(
    PaymentReconciliationApiFactory factory) : IClassFixture<PaymentReconciliationApiFactory>
{
    [Fact]
    public async Task Reconcile_ShouldDetectSeededMismatch_AndAlertOpsThroughOutbox()
    {
        factory.Gateway.Reset();
        factory.Ops.Reset();
        var seeded = await SeedCapturedPaymentAsync();
        factory.Gateway.SetStatus(new PaymentGatewayStatus(
            seeded.ProviderReference,
            PaymentStatus.Authorized,
            seeded.AmountTetri,
            "GEL",
            0));

        await using (var scope = factory.Services.CreateAsyncScope())
        {
            var reconciliation = scope.ServiceProvider
                .GetRequiredService<IPaymentReconciliationService>();
            await reconciliation.ReconcileAsync();
            await reconciliation.ReconcileAsync();
        }

        OutboxMessage alert;
        await using (var scope = factory.Services.CreateAsyncScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            alert = await db.OutboxMessages
                .AsNoTracking()
                .SingleAsync(message =>
                    message.Type == OutboxMessageTypes.PaymentReconciliationMismatch
                    && message.ProcessedAtUtc == null);
        }

        using (var payload = JsonDocument.Parse(alert.PayloadJson))
        {
            payload.RootElement.EnumerateObject().Select(property => property.Name)
                .Should().Equal("paymentId");
            payload.RootElement.GetProperty("paymentId").GetInt64().Should().Be(seeded.PaymentId);
        }

        await using (var scope = factory.Services.CreateAsyncScope())
        {
            (await scope.ServiceProvider.GetRequiredService<OutboxProcessor>()
                .ProcessDueAsync(CancellationToken.None)).Should().Be(1);
        }

        factory.Ops.Messages.Should().ContainSingle()
            .Which.Should().Contain("Payment reconciliation mismatch")
            .And.Contain(seeded.PublicCode)
            .And.Contain($"Payment: {seeded.PaymentId}")
            .And.Contain("Local: Captured")
            .And.Contain("Provider: Authorized")
            .And.Contain("status local=Captured provider=Authorized");
    }

    private async Task<SeededPayment> SeedCapturedPaymentAsync()
    {
        var suffix = Guid.NewGuid().ToString("n");
        long routeId;
        await using (var scope = factory.Services.CreateAsyncScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            var place = new Place
            {
                Slug = $"reconciliation-place-{suffix}",
                NameEn = "Reconciliation test departure",
                Region = "Test",
            };
            var route = new RouteProduct
            {
                Slug = $"reconciliation-route-{suffix}",
                TitleEn = "Reconciliation test route",
                SummaryEn = "Synthetic route for payment reconciliation.",
                Type = RouteType.Transfer,
                DurationHours = 1,
                DeparturePlace = place,
                Published = true,
            };
            db.RouteProducts.Add(route);
            await db.SaveChangesAsync();
            routeId = route.Id;
        }

        BookingEntity booking;
        await using (var scope = factory.Services.CreateAsyncScope())
        {
            booking = new BookingEntity
            {
                RouteProductId = routeId,
                VehicleClassId = 1,
                TravelDate = new DateOnly(2099, 2, 1),
                PickupTime = new TimeOnly(10, 0),
                PickupText = "Reconciliation test pickup",
                Pax = 2,
                ContactName = "Reconciliation Test Traveler",
                ContactEmail = $"reconciliation-{suffix}@example.test",
                ContactPhone = "+995 000 000 000",
                Status = BookingStatus.PendingPayment,
                Source = BookingSource.Web,
                PaymentMethod = PaymentMethod.Online,
                DispatchMode = DispatchMode.Broadcast,
                PriceSnapshotJson = """{"totalTetri":15000}""",
                TotalTetri = 15_000,
            };
            await scope.ServiceProvider.GetRequiredService<IBookingStateMachine>()
                .CreateAsync(booking, BookingActor.Traveler);
        }

        await using (var scope = factory.Services.CreateAsyncScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            var payment = new Payment
            {
                BookingId = booking.Id,
                Provider = PaymentProviderNames.Fake,
                AmountTetri = booking.TotalTetri,
            };
            db.Payments.Add(payment);
            await db.SaveChangesAsync();
            payment.ProviderReference = $"fake-p{payment.Id}";
            payment.TryAdvanceTo(PaymentStatus.Captured, DateTime.UtcNow).Should().BeTrue();
            await db.SaveChangesAsync();
            await db.OutboxMessages.ExecuteDeleteAsync();
            return new SeededPayment(
                booking.PublicCode,
                payment.Id,
                payment.ProviderReference,
                payment.AmountTetri);
        }
    }

    private sealed record SeededPayment(
        string PublicCode,
        long PaymentId,
        string ProviderReference,
        int AmountTetri);
}
