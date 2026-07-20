using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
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

public sealed class AdminRefundEndpointsTests(
    PaymentFlowApiFactory factory) : IClassFixture<PaymentFlowApiFactory>
{
    private sealed record AuthResult(string AccessToken);

    private sealed record RefundDto(
        long Id,
        int AmountTetri,
        string Reason,
        string Status);

    private sealed record RefundOverviewDto(
        string PaymentStatus,
        int PaymentAmountTetri,
        int RefundableTetri,
        bool CanRefund,
        List<RefundDto> Refunds);

    [Fact]
    public async Task ManualRefund_ShouldCreateAuditedRow_AndExecuteThroughOutbox()
    {
        factory.Gateway.Reset();
        var seeded = await SeedOnlinePaymentAsync(PaymentStatus.Captured);
        using var client = CreateClient();
        await AuthorizeAsAdminAsync(client);

        var response = await client.PostAsJsonAsync(
            $"/api/v1/admin/bookings/{seeded.BookingId}/refunds",
            new
            {
                amountTetri = 5_000,
                reason = "Operations approved a partial service refund",
            });

        response.StatusCode.Should().Be(HttpStatusCode.Accepted);
        var overview = (await response.Content.ReadFromJsonAsync<RefundOverviewDto>())!;
        overview.PaymentStatus.Should().Be("captured");
        overview.PaymentAmountTetri.Should().Be(15_000);
        overview.RefundableTetri.Should().Be(10_000);
        overview.CanRefund.Should().BeFalse();
        var refund = overview.Refunds.Should().ContainSingle().Subject;
        refund.Status.Should().Be("initiated");
        refund.AmountTetri.Should().Be(5_000);

        await WithDbAsync(async db =>
        {
            var refundMessages = await db.OutboxMessages
                .Where(row => row.Type == OutboxMessageTypes.PaymentInitiateRefund)
                .ToListAsync();
            var message = refundMessages.Single(row =>
            {
                using var payload = JsonDocument.Parse(row.PayloadJson);
                return payload.RootElement.TryGetProperty("refundId", out var value)
                    && value.GetInt64() == refund.Id;
            });
            message.ProcessedAtUtc.Should().BeNull();

            var audit = await db.AuditLog.SingleAsync(row =>
                row.Entity == nameof(Refund)
                && row.EntityId == refund.Id
                && row.Action == AuditAction.Created);
            audit.AdminUserId.Should().NotBeNull();
            using var diff = JsonDocument.Parse(audit.DiffJson);
            var values = diff.RootElement.GetProperty("values");
            values.GetProperty("amountTetri").GetInt32().Should().Be(5_000);
            values.GetProperty("reason").GetString()
                .Should().Be("Operations approved a partial service refund");
            return 0;
        });

        await ProcessOutboxAsync();

        await WithDbAsync(async db =>
        {
            (await db.Refunds.SingleAsync(row => row.Id == refund.Id))
                .Status.Should().Be(RefundStatus.Succeeded);
            (await db.Payments.SingleAsync(row => row.Id == seeded.PaymentId))
                .Status.Should().Be(PaymentStatus.Captured);
            return 0;
        });
        factory.Gateway.RefundCalls.Should().Be(1);
    }

    [Fact]
    public async Task ManualRefund_ShouldRejectPartialAuthorizationReversal()
    {
        factory.Gateway.Reset();
        var seeded = await SeedOnlinePaymentAsync(PaymentStatus.Authorized);
        using var client = CreateClient();
        await AuthorizeAsAdminAsync(client);

        var response = await client.PostAsJsonAsync(
            $"/api/v1/admin/bookings/{seeded.BookingId}/refunds",
            new { amountTetri = 5_000, reason = "Partial hold release" });

        response.StatusCode.Should().Be(HttpStatusCode.UnprocessableEntity);
        await WithDbAsync(async db =>
        {
            (await db.Refunds.CountAsync(row => row.PaymentId == seeded.PaymentId))
                .Should().Be(0);
            return 0;
        });
    }

    [Fact]
    public async Task RefundEndpoints_ShouldRequireAdmin()
    {
        using var client = CreateClient();

        var response = await client.GetAsync("/api/v1/admin/bookings/1/refunds");

        response.StatusCode.Should().Be(HttpStatusCode.Unauthorized);
    }

    private async Task<SeededPayment> SeedOnlinePaymentAsync(PaymentStatus status)
    {
        var suffix = Guid.NewGuid().ToString("n");
        var routeId = await WithDbAsync(async db =>
        {
            var place = new Place
            {
                Slug = $"admin-refund-place-{suffix}",
                NameEn = "Refund test departure",
                Region = "Test",
            };
            var route = new RouteProduct
            {
                Slug = $"admin-refund-route-{suffix}",
                TitleEn = "Refund test route",
                SummaryEn = "Synthetic route for refund endpoint tests.",
                Type = RouteType.Transfer,
                DurationHours = 1,
                DeparturePlace = place,
                Published = true,
            };
            db.RouteProducts.Add(route);
            await db.SaveChangesAsync();
            return route.Id;
        });

        var booking = new BookingEntity
        {
            RouteProductId = routeId,
            VehicleClassId = 1,
            PickupText = "Refund test pickup",
            Pax = 2,
            ContactName = "Refund Test Traveler",
            ContactEmail = $"refund-{suffix}@example.test",
            ContactPhone = "+995 000 000 000",
            Status = BookingStatus.PendingPayment,
            Source = BookingSource.Web,
            PaymentMethod = PaymentMethod.Online,
            DispatchMode = DispatchMode.Broadcast,
            PriceSnapshotJson = """{"totalTetri":15000}""",
            TotalTetri = 15_000,
        };
        booking.SetPickup(
            DateOnly.FromDateTime(DateTime.UtcNow.AddDays(20)),
            new TimeOnly(10, 0));
        var created = await WithMachineAsync(machine =>
            machine.CreateAsync(booking, BookingActor.Traveler));

        var paymentId = await WithDbAsync(async db =>
        {
            var payment = new Payment
            {
                BookingId = created.Id,
                Provider = PaymentProviderNames.Fake,
                ProviderReference = "temporary",
                AmountTetri = 15_000,
                Status = status,
                AuthorizedAtUtc = DateTime.UtcNow,
                CapturedAtUtc = status == PaymentStatus.Captured ? DateTime.UtcNow : null,
            };
            db.Payments.Add(payment);
            await db.SaveChangesAsync();
            payment.ProviderReference = $"fake-p{payment.Id}";
            await db.SaveChangesAsync();
            return payment.Id;
        });

        return new SeededPayment(created.Id, paymentId);
    }

    private HttpClient CreateClient() => factory.CreateClient(new()
    {
        BaseAddress = new Uri("https://localhost"),
        HandleCookies = false,
    });

    private static async Task AuthorizeAsAdminAsync(HttpClient client)
    {
        var login = await client.PostAsJsonAsync("/api/v1/auth/login", new
        {
            email = PostgresApiFactory.AdminEmail,
            password = PostgresApiFactory.AdminPassword,
            turnstileToken = "verified-token",
        });
        login.StatusCode.Should().Be(HttpStatusCode.OK);
        var token = (await login.Content.ReadFromJsonAsync<AuthResult>())!.AccessToken;
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);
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

    private sealed record SeededPayment(long BookingId, long PaymentId);
}
