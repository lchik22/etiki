using System.Net;
using System.Net.Http.Json;
using Api.Domain;
using Api.Infrastructure;
using Api.Modules.Booking;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using BookingEntity = Api.Domain.Booking;

namespace Api.Tests;

[Collection(PostgresCollection.Name)]
public class BookingManageLinksTests(PostgresApiFactory factory)
{
    [Fact]
    public void IssueToken_ShouldBindCredentialToBookingAndPurpose()
    {
        using var scope = factory.Services.CreateScope();
        var links = scope.ServiceProvider.GetRequiredService<IBookingManageLinkService>();

        var viewToken = links.IssueToken(42, BookingManageTokenPurpose.View);
        var cancelToken = links.IssueToken(42, BookingManageTokenPurpose.Cancel);

        links.TryReadToken(viewToken, BookingManageTokenPurpose.View, out var viewBookingId)
            .Should().BeTrue();
        viewBookingId.Should().Be(42);
        links.TryReadToken(viewToken, BookingManageTokenPurpose.Cancel, out _)
            .Should().BeFalse();
        links.TryReadToken(cancelToken, BookingManageTokenPurpose.Cancel, out var cancelBookingId)
            .Should().BeTrue();
        cancelBookingId.Should().Be(42);
        links.TryReadToken(cancelToken, BookingManageTokenPurpose.View, out _)
            .Should().BeFalse();
        links.TryReadToken(viewToken + "tampered", BookingManageTokenPurpose.View, out _)
            .Should().BeFalse();
    }

    [Fact]
    public void IssueViewUrl_ShouldKeepCredentialOutOfServerRequestTarget()
    {
        using var scope = factory.Services.CreateScope();
        var links = scope.ServiceProvider.GetRequiredService<IBookingManageLinkService>();

        var url = new Uri(links.IssueViewUrl(42, "en"));

        url.AbsolutePath.Should().Be("/en/bookings/manage");
        url.Query.Should().BeEmpty();
        url.Fragment.Should().StartWith("#token=");
        var token = Uri.UnescapeDataString(url.Fragment["#token=".Length..]);
        links.TryReadToken(token, BookingManageTokenPurpose.View, out var bookingId)
            .Should().BeTrue();
        bookingId.Should().Be(42);
    }

    [Fact]
    public async Task ManageLink_ShouldViewCancelAndAnswerCancellationReplayIdempotently()
    {
        var item = await CreatePendingBookingAsync();
        string viewToken;
        using (var scope = factory.Services.CreateScope())
        {
            viewToken = scope.ServiceProvider
                .GetRequiredService<IBookingManageLinkService>()
                .IssueToken(item.BookingId, BookingManageTokenPurpose.View);
        }
        using var client = factory.CreateClient();

        var wrongPurpose = await client.PostAsJsonAsync(
            "/api/v1/bookings/manage/cancel",
            new BookingManageTokenRequest(viewToken));
        wrongPurpose.StatusCode.Should().Be(HttpStatusCode.NotFound);

        var viewResponse = await client.PostAsJsonAsync(
            "/api/v1/bookings/manage/view",
            new BookingManageTokenRequest(viewToken));

        viewResponse.StatusCode.Should().Be(HttpStatusCode.OK);
        viewResponse.Headers.CacheControl!.NoStore.Should().BeTrue();
        var view = (await viewResponse.Content.ReadFromJsonAsync<BookingManageViewResponse>())!;
        view.PublicCode.Should().Be(item.PublicCode);
        view.Status.Should().Be("pending_confirmation");
        view.RouteTitle.Should().Be("Manage Link Test Route");
        view.VehicleClassName.Should().Be("Sedan");
        view.CanCancel.Should().BeTrue();
        view.CancellationRefundTetri.Should().Be(25_000);
        view.CancelToken.Should().NotBeNullOrWhiteSpace();

        var cancelResponse = await client.PostAsJsonAsync(
            "/api/v1/bookings/manage/cancel",
            new BookingManageTokenRequest(view.CancelToken!));
        cancelResponse.StatusCode.Should().Be(HttpStatusCode.OK);
        cancelResponse.Headers.CacheControl!.NoStore.Should().BeTrue();
        var cancellation =
            (await cancelResponse.Content.ReadFromJsonAsync<BookingManageCancelResponse>())!;
        cancellation.Status.Should().Be("cancelled_by_traveler");
        cancellation.RefundTetri.Should().Be(25_000);

        var replayResponse = await client.PostAsJsonAsync(
            "/api/v1/bookings/manage/cancel",
            new BookingManageTokenRequest(view.CancelToken!));
        replayResponse.StatusCode.Should().Be(HttpStatusCode.OK);
        (await replayResponse.Content.ReadFromJsonAsync<BookingManageCancelResponse>())!
            .RefundTetri.Should().Be(cancellation.RefundTetri);

        var terminalViewResponse = await client.PostAsJsonAsync(
            "/api/v1/bookings/manage/view",
            new BookingManageTokenRequest(viewToken));
        var terminalView =
            (await terminalViewResponse.Content.ReadFromJsonAsync<BookingManageViewResponse>())!;
        terminalView.Status.Should().Be("cancelled_by_traveler");
        terminalView.CanCancel.Should().BeFalse();
        terminalView.CancellationRefundTetri.Should().BeNull();
        terminalView.CancelToken.Should().BeNull();

        await using var assertionScope = factory.Services.CreateAsyncScope();
        var db = assertionScope.ServiceProvider.GetRequiredService<AppDbContext>();
        (await db.Bookings.SingleAsync(row => row.Id == item.BookingId))
            .Status.Should().Be(BookingStatus.CancelledByTraveler);
        (await db.BookingDispatchOffers.SingleAsync(row => row.Id == item.OfferId))
            .Status.Should().Be(DispatchOfferStatus.Expired);
        var transitions = await db.BookingStateTransitions
            .Where(row => row.BookingId == item.BookingId)
            .OrderBy(row => row.Id)
            .ToListAsync();
        transitions.Should().HaveCount(2);
        transitions[^1].ToStatus.Should().Be(BookingStatus.CancelledByTraveler);
        transitions[^1].ActorType.Should().Be(BookingActorType.Traveler);
        transitions[^1].ActorId.Should().BeNull();
        (await db.OutboxMessages.CountAsync(message =>
            message.Type == OutboxMessageTypes.EmailBookingCancelledByTraveler
            && EF.Functions.JsonContains(
                message.PayloadJson,
                $$"""{"bookingId":{{item.BookingId}}}""")))
            .Should().Be(1, "a replay must not queue another lifecycle email");
        var cancellationMessageTypes = await db.OutboxMessages
            .Where(message => EF.Functions.JsonContains(
                message.PayloadJson,
                $$"""{"bookingId":{{item.BookingId}}}"""))
            .Select(message => message.Type)
            .ToListAsync();
        cancellationMessageTypes.Should().NotContain(type =>
            type.Contains("refund", StringComparison.OrdinalIgnoreCase),
            "payment-backed refund execution is not part of cancellation calculation");
    }

    [Fact]
    public async Task View_ShouldRejectTamperedCredential_WithoutExposingBooking()
    {
        var item = await CreatePendingBookingAsync();
        string token;
        using (var scope = factory.Services.CreateScope())
        {
            token = scope.ServiceProvider
                .GetRequiredService<IBookingManageLinkService>()
                .IssueToken(item.BookingId, BookingManageTokenPurpose.View);
        }
        using var client = factory.CreateClient();

        var response = await client.PostAsJsonAsync(
            "/api/v1/bookings/manage/view",
            new BookingManageTokenRequest(token + "tampered"));

        response.StatusCode.Should().Be(HttpStatusCode.NotFound);
        response.Headers.CacheControl!.NoStore.Should().BeTrue();
        await using var assertionScope = factory.Services.CreateAsyncScope();
        var db = assertionScope.ServiceProvider.GetRequiredService<AppDbContext>();
        (await db.Bookings.SingleAsync(row => row.Id == item.BookingId))
            .Status.Should().Be(BookingStatus.PendingConfirmation);
    }

    private async Task<ManageBookingSeed> CreatePendingBookingAsync()
    {
        var suffix = Guid.NewGuid().ToString("n");
        long routeId;
        long driverId;
        await using (var scope = factory.Services.CreateAsyncScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            var place = new Place
            {
                Slug = $"manage-place-{suffix}",
                NameEn = "Manage Link Test Place",
                Region = "Test",
            };
            var route = new RouteProduct
            {
                Slug = $"manage-route-{suffix}",
                TitleEn = "Manage Link Test Route",
                SummaryEn = "Synthetic route for guest manage-link tests.",
                Type = RouteType.Transfer,
                DurationHours = 2,
                DeparturePlace = place,
                Published = true,
            };
            var driver = new Driver
            {
                DisplayName = $"Manage Driver {suffix}"[..30],
                Photo = "drivers/manage-test.webp",
                Status = DriverStatus.Active,
            };
            db.AddRange(route, driver);
            await db.SaveChangesAsync();
            routeId = route.Id;
            driverId = driver.Id;
        }

        var booking = new BookingEntity
        {
            RouteProductId = routeId,
            VehicleClassId = 1,
            TravelDate = DateOnly.FromDateTime(DateTime.UtcNow.AddDays(30)),
            PickupTime = new TimeOnly(10, 0),
            PickupText = "Manage test pickup",
            DropoffText = "Manage test destination",
            Pax = 2,
            ContactName = "Manage Test Traveler",
            ContactEmail = $"manage-{suffix}@example.test",
            ContactPhone = "+995 000 000 000",
            Status = BookingStatus.PendingConfirmation,
            Source = BookingSource.Web,
            PaymentMethod = PaymentMethod.Online,
            DispatchMode = DispatchMode.Direct,
            PriceSnapshotJson = """{"totalTetri":25000}""",
            TotalTetri = 25_000,
        };
        long bookingId;
        string publicCode;
        await using (var scope = factory.Services.CreateAsyncScope())
        {
            var created = await scope.ServiceProvider
                .GetRequiredService<IBookingStateMachine>()
                .CreateAsync(booking, BookingActor.Traveler);
            bookingId = created.Id;
            publicCode = created.PublicCode;
        }

        long offerId;
        await using (var scope = factory.Services.CreateAsyncScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            var offer = new BookingDispatchOffer
            {
                BookingId = bookingId,
                DriverId = driverId,
            };
            db.BookingDispatchOffers.Add(offer);
            await db.SaveChangesAsync();
            offerId = offer.Id;
        }

        return new ManageBookingSeed(bookingId, offerId, publicCode);
    }

    private sealed record ManageBookingSeed(long BookingId, long OfferId, string PublicCode);
}
