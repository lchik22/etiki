using System.Net;
using System.Text;
using System.Text.Json;
using Api.Domain;
using Api.Infrastructure;
using Api.Infrastructure.Outbox;
using Api.Modules.Booking;
using Api.Modules.Payments;
using FluentAssertions;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using BookingEntity = Api.Domain.Booking;

namespace Api.Tests;

public sealed class PaymentCallbackEndpointsTests(
    FlittCallbackApiFactory factory) : IClassFixture<FlittCallbackApiFactory>
{
    private const int AmountTetri = 12_500;

    [Fact]
    public async Task Callback_ShouldAcknowledgeAfterDurableEnqueue_ThenAuthorizeFromStatusLookup()
    {
        factory.Flitt.Reset();
        var seeded = await SeedPaymentAsync();
        var rawPayload = SignedCallback(seeded.PaymentId, "processing");
        using var client = CreateClient();

        using var response = await SendCallbackAsync(client, rawPayload);

        response.StatusCode.Should().Be(HttpStatusCode.OK);
        factory.Flitt.Calls.Should().Be(0);
        var accepted = await CallbackForRawPayloadAsync(rawPayload);
        accepted.Event.Provider.Should().Be(PaymentProviderNames.Flitt);
        accepted.Event.RawPayloadJson.Should().Be(rawPayload);
        accepted.Event.Note.Should().BeNull();
        accepted.Outbox.ProcessedAtUtc.Should().BeNull();

        await ProcessOutboxAsync();

        var resolved = await CallbackEventAsync(accepted.Event.Id);
        var payment = await PaymentAsync(seeded.PaymentId);
        resolved.PaymentId.Should().Be(seeded.PaymentId);
        resolved.ProviderReference.Should().Be($"etiki-p{seeded.PaymentId}");
        resolved.ResolvedStatus.Should().Be(PaymentStatus.Authorized);
        resolved.Note.Should().Be(PaymentEventNotes.Advanced);
        payment.Status.Should().Be(PaymentStatus.Authorized);
        payment.AuthorizedAtUtc.Should().NotBeNull();
        (await BookingStatusAsync(seeded.BookingId)).Should().Be(BookingStatus.PendingConfirmation);
        (await OfferCountAsync(seeded.BookingId)).Should().Be(1);
        factory.Flitt.Calls.Should().Be(1);
    }

    [Fact]
    public async Task Callback_ShouldRecordForgedPayload_WithoutStatusLookupOrStateChange()
    {
        factory.Flitt.Reset();
        var seeded = await SeedPaymentAsync();
        var callback = Callback(seeded.PaymentId, "approved");
        callback["signature"] = "0000000000000000000000000000000000000000";
        var rawPayload = JsonSerializer.Serialize(callback);
        using var client = CreateClient();

        using var response = await SendCallbackAsync(client, rawPayload);
        await ProcessOutboxAsync();

        response.StatusCode.Should().Be(HttpStatusCode.OK);
        var paymentEvent = (await CallbackForRawPayloadAsync(rawPayload)).Event;
        paymentEvent.Note.Should().Be(PaymentEventNotes.AuthenticationFailed);
        paymentEvent.ResolvedStatus.Should().BeNull();
        (await PaymentAsync(seeded.PaymentId)).Status.Should().Be(PaymentStatus.Pending);
        (await BookingStatusAsync(seeded.BookingId)).Should().Be(BookingStatus.PendingPayment);
        factory.Flitt.Calls.Should().Be(0);
    }

    [Theory]
    [InlineData("")]
    [InlineData("not-json")]
    [InlineData("{\"order_id\":\"etiki-p999999\"}")]
    public async Task Callback_ShouldRetainUnauthenticatedBody_AsTerminalAudit(string rawPayload)
    {
        factory.Flitt.Reset();
        using var client = CreateClient();

        using var response = await SendCallbackAsync(client, rawPayload);
        await ProcessOutboxAsync();

        response.StatusCode.Should().Be(HttpStatusCode.OK);
        var paymentEvent = (await CallbackForRawPayloadAsync(rawPayload)).Event;
        paymentEvent.RawPayloadJson.Should().Be(rawPayload);
        paymentEvent.Note.Should().Be(PaymentEventNotes.AuthenticationFailed);
        paymentEvent.PaymentId.Should().BeNull();
        paymentEvent.ResolvedStatus.Should().BeNull();
        factory.Flitt.Calls.Should().Be(0);
    }

    [Fact]
    public async Task Callback_ShouldUseAuthoritativeStatus_InsteadOfCallbackClaim()
    {
        factory.Flitt.Reset(orderStatus: "declined");
        var seeded = await SeedPaymentAsync();
        var rawPayload = SignedCallback(seeded.PaymentId, "approved");
        using var client = CreateClient();

        using var response = await SendCallbackAsync(client, rawPayload);
        await ProcessOutboxAsync();

        response.StatusCode.Should().Be(HttpStatusCode.OK);
        var paymentEvent = (await CallbackForRawPayloadAsync(rawPayload)).Event;
        paymentEvent.ResolvedStatus.Should().Be(PaymentStatus.Failed);
        paymentEvent.Note.Should().Be(PaymentEventNotes.Advanced);
        (await PaymentAsync(seeded.PaymentId)).Status.Should().Be(PaymentStatus.Failed);
        factory.Flitt.Calls.Should().Be(1);
    }

    [Fact]
    public async Task Callback_ShouldRecordSignedUnknownOrder_WithoutChangingAnotherPayment()
    {
        factory.Flitt.Reset();
        var seeded = await SeedPaymentAsync();
        var rawPayload = SignedCallback(9_000_000_000, "approved");
        using var client = CreateClient();

        using var response = await SendCallbackAsync(client, rawPayload);
        await ProcessOutboxAsync();

        response.StatusCode.Should().Be(HttpStatusCode.OK);
        var paymentEvent = (await CallbackForRawPayloadAsync(rawPayload)).Event;
        paymentEvent.ProviderReference.Should().Be("etiki-p9000000000");
        paymentEvent.Note.Should().Be(PaymentEventNotes.UnknownPayment);
        paymentEvent.PaymentId.Should().BeNull();
        (await PaymentAsync(seeded.PaymentId)).Status.Should().Be(PaymentStatus.Pending);
        factory.Flitt.Calls.Should().Be(1);
    }

    [Fact]
    public async Task Callback_ShouldFinishUnknownProviderOrder_WithoutRetryingPermanentError()
    {
        factory.Flitt.Reset(apiErrorCode: 1018);
        var rawPayload = SignedCallback(9_000_000_001, "approved");
        using var client = CreateClient();

        using var response = await SendCallbackAsync(client, rawPayload);
        await ProcessOutboxAsync();

        response.StatusCode.Should().Be(HttpStatusCode.OK);
        var callback = await CallbackForRawPayloadAsync(rawPayload);
        callback.Event.ProviderReference.Should().Be("etiki-p9000000001");
        callback.Event.Note.Should().Be(PaymentEventNotes.UnknownPayment);
        callback.Event.PaymentId.Should().BeNull();
        callback.Outbox.ProcessedAtUtc.Should().NotBeNull();
        callback.Outbox.Attempts.Should().Be(1);
        callback.Outbox.LastError.Should().BeNull();
        factory.Flitt.Calls.Should().Be(1);
    }

    [Fact]
    public async Task Callback_ShouldIgnoreReplayAfterASecondAuthoritativeLookup()
    {
        factory.Flitt.Reset();
        var seeded = await SeedPaymentAsync();
        var rawPayload = SignedCallback(seeded.PaymentId, "approved");
        using var client = CreateClient();

        using (var first = await SendCallbackAsync(client, rawPayload))
        {
            first.StatusCode.Should().Be(HttpStatusCode.OK);
        }
        await ProcessOutboxAsync();
        var authorizedAt = (await PaymentAsync(seeded.PaymentId)).AuthorizedAtUtc;

        using (var replay = await SendCallbackAsync(client, rawPayload))
        {
            replay.StatusCode.Should().Be(HttpStatusCode.OK);
        }
        await ProcessOutboxAsync();

        var payment = await PaymentAsync(seeded.PaymentId);
        var events = await CallbackEventsAsync($"etiki-p{seeded.PaymentId}");
        payment.Status.Should().Be(PaymentStatus.Authorized);
        payment.AuthorizedAtUtc.Should().Be(authorizedAt);
        events.Select(row => row.Note).Should().BeEquivalentTo(
            [PaymentEventNotes.Advanced, PaymentEventNotes.IgnoredNonAdvancing]);
        factory.Flitt.Calls.Should().Be(2);
    }

    [Fact]
    public async Task Callback_ShouldRejectAuthoritativeAmountMismatch_WithoutStateChange()
    {
        factory.Flitt.Reset(amountTetri: AmountTetri - 1);
        var seeded = await SeedPaymentAsync();
        var rawPayload = SignedCallback(seeded.PaymentId, "approved");
        using var client = CreateClient();

        using var response = await SendCallbackAsync(client, rawPayload);
        await ProcessOutboxAsync();

        response.StatusCode.Should().Be(HttpStatusCode.OK);
        var paymentEvent = (await CallbackForRawPayloadAsync(rawPayload)).Event;
        paymentEvent.ResolvedStatus.Should().Be(PaymentStatus.Authorized);
        paymentEvent.Note.Should().Be(PaymentEventNotes.ReconciliationMismatch);
        (await PaymentAsync(seeded.PaymentId)).Status.Should().Be(PaymentStatus.Pending);
    }

    [Fact]
    public async Task Callback_ShouldRejectBodyAboveDocumentedEnvelopeLimit_WithoutAuditRow()
    {
        using var client = CreateClient();
        var countBefore = await PaymentEventCountAsync();
        var oversized = new string('x', 64 * 1024 + 1);

        using var response = await SendCallbackAsync(client, oversized);

        response.StatusCode.Should().Be(HttpStatusCode.RequestEntityTooLarge);
        (await PaymentEventCountAsync()).Should().Be(countBefore);
    }

    private HttpClient CreateClient() => factory.CreateClient(new WebApplicationFactoryClientOptions
    {
        BaseAddress = new Uri("https://localhost"),
        HandleCookies = false,
    });

    private static async Task<HttpResponseMessage> SendCallbackAsync(
        HttpClient client,
        string rawPayload)
    {
        using var content = new StringContent(rawPayload, Encoding.UTF8, "application/json");
        return await client.PostAsync("/api/v1/payments/callback", content);
    }

    private async Task ProcessOutboxAsync()
    {
        await using var scope = factory.Services.CreateAsyncScope();
        await scope.ServiceProvider.GetRequiredService<OutboxProcessor>()
            .ProcessDueAsync(CancellationToken.None);
    }

    private async Task<(long BookingId, long PaymentId)> SeedPaymentAsync()
    {
        var suffix = Guid.NewGuid().ToString("n");
        long routeId;
        long driverId;
        await using (var scope = factory.Services.CreateAsyncScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            var place = new Place
            {
                Slug = $"callback-place-{suffix}",
                NameEn = "Callback Test Place",
                Region = "Test",
            };
            var route = new RouteProduct
            {
                Slug = $"callback-route-{suffix}",
                TitleEn = "Callback Test Route",
                SummaryEn = "Synthetic route for payment callback tests.",
                Type = RouteType.Transfer,
                DurationHours = 1,
                DeparturePlace = place,
                Published = true,
            };
            db.RouteProducts.Add(route);
            var driver = new Driver
            {
                DisplayName = $"Callback Driver {suffix[..8]}",
                Photo = "drivers/callback-test.webp",
                Status = DriverStatus.Active,
            };
            db.Drivers.Add(driver);
            await db.SaveChangesAsync();
            db.Vehicles.Add(new Vehicle
            {
                DriverId = driver.Id,
                VehicleClassId = 1,
                Make = "Test",
                Model = "Callback",
                Year = 2025,
                Plate = $"CB{driver.Id}",
                Seats = 4,
            });
            await db.SaveChangesAsync();
            routeId = route.Id;
            driverId = driver.Id;
        }

        long bookingId;
        await using (var scope = factory.Services.CreateAsyncScope())
        {
            var stateMachine = scope.ServiceProvider.GetRequiredService<IBookingStateMachine>();
            var booking = new BookingEntity
            {
                RouteProductId = routeId,
                VehicleClassId = 1,
                TravelDate = new DateOnly(2026, 12, 20),
                PickupTime = new TimeOnly(9, 0),
                PickupText = "Callback test pickup",
                Pax = 2,
                ContactName = "Callback Test Traveler",
                ContactEmail = "callback-traveler@example.test",
                ContactPhone = "+995 000 000 000",
                Status = BookingStatus.PendingPayment,
                Source = BookingSource.Web,
                PaymentMethod = PaymentMethod.Online,
                DispatchMode = DispatchMode.Direct,
                RequestedDriverId = driverId,
                PriceSnapshotJson = $$"""{"totalTetri":{{AmountTetri}}}""",
                TotalTetri = AmountTetri,
            };
            bookingId = (await stateMachine.CreateAsync(booking, BookingActor.Traveler)).Id;
        }

        await using (var scope = factory.Services.CreateAsyncScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            var payment = new Payment
            {
                BookingId = bookingId,
                Provider = PaymentProviderNames.Flitt,
                AmountTetri = AmountTetri,
                Status = PaymentStatus.Pending,
            };
            db.Payments.Add(payment);
            await db.SaveChangesAsync();
            payment.ProviderReference = $"etiki-p{payment.Id}";
            await db.SaveChangesAsync();
            return (bookingId, payment.Id);
        }
    }

    private static Dictionary<string, object?> Callback(long paymentId, string claimedStatus) => new()
    {
        ["response_status"] = "success",
        ["order_status"] = claimedStatus,
        ["order_id"] = $"etiki-p{paymentId}",
        ["merchant_id"] = FlittCallbackApiFactory.MerchantId,
        ["amount"] = AmountTetri.ToString(System.Globalization.CultureInfo.InvariantCulture),
        ["currency"] = "GEL",
    };

    private static string SignedCallback(long paymentId, string claimedStatus)
    {
        var callback = Callback(paymentId, claimedStatus);
        callback["signature"] = FlittSignature.Generate(
            FlittCallbackApiFactory.PaymentSecret,
            callback);
        return $"\n{JsonSerializer.Serialize(callback)}\n";
    }

    private async Task<(PaymentEvent Event, OutboxMessage Outbox)> CallbackForRawPayloadAsync(
        string rawPayload)
    {
        await using var scope = factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var paymentEvent = await db.PaymentEvents
            .AsNoTracking()
            .SingleAsync(row => row.RawPayloadJson == rawPayload);
        var candidates = await db.OutboxMessages
            .AsNoTracking()
            .Where(row => row.Type == OutboxMessageTypes.PaymentResolveCallback)
            .ToListAsync();
        var outbox = candidates.Single(row => PaymentEventId(row.PayloadJson) == paymentEvent.Id);
        return (paymentEvent, outbox);
    }

    private static long PaymentEventId(string payloadJson)
    {
        using var payload = JsonDocument.Parse(payloadJson);
        return payload.RootElement.GetProperty("paymentEventId").GetInt64();
    }

    private async Task<PaymentEvent> CallbackEventAsync(long paymentEventId)
    {
        await using var scope = factory.Services.CreateAsyncScope();
        return await scope.ServiceProvider.GetRequiredService<AppDbContext>().PaymentEvents
            .AsNoTracking()
            .SingleAsync(row => row.Id == paymentEventId);
    }

    private async Task<List<PaymentEvent>> CallbackEventsAsync(string providerReference)
    {
        await using var scope = factory.Services.CreateAsyncScope();
        return await scope.ServiceProvider.GetRequiredService<AppDbContext>().PaymentEvents
            .AsNoTracking()
            .Where(row => row.ProviderReference == providerReference)
            .OrderBy(row => row.Id)
            .ToListAsync();
    }

    private async Task<Payment> PaymentAsync(long paymentId)
    {
        await using var scope = factory.Services.CreateAsyncScope();
        return await scope.ServiceProvider.GetRequiredService<AppDbContext>().Payments
            .AsNoTracking()
            .SingleAsync(row => row.Id == paymentId);
    }

    private async Task<BookingStatus> BookingStatusAsync(long bookingId)
    {
        await using var scope = factory.Services.CreateAsyncScope();
        return await scope.ServiceProvider.GetRequiredService<AppDbContext>().Bookings
            .Where(row => row.Id == bookingId)
            .Select(row => row.Status)
            .SingleAsync();
    }

    private async Task<int> OfferCountAsync(long bookingId)
    {
        await using var scope = factory.Services.CreateAsyncScope();
        return await scope.ServiceProvider.GetRequiredService<AppDbContext>()
            .BookingDispatchOffers.CountAsync(row => row.BookingId == bookingId);
    }

    private async Task<int> PaymentEventCountAsync()
    {
        await using var scope = factory.Services.CreateAsyncScope();
        return await scope.ServiceProvider.GetRequiredService<AppDbContext>().PaymentEvents.CountAsync();
    }
}
