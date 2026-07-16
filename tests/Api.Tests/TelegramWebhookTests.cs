using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using Api.Domain;
using Api.Infrastructure;
using Api.Modules.Booking;
using Api.Modules.Identity;
using Api.Modules.Notifications;
using FluentAssertions;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.WebUtilities;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using BookingEntity = Api.Domain.Booking;

namespace Api.Tests;

public class TelegramWebhookTests(
    TelegramOutboxApiFactory factory) : IClassFixture<TelegramOutboxApiFactory>, IAsyncLifetime
{
    private const string WebhookSecret = "test-webhook-secret";
    private static readonly DateOnly TravelDate = new(2026, 12, 5);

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

    private HttpClient CreateClient() => factory.CreateClient(new WebApplicationFactoryClientOptions
    {
        BaseAddress = new Uri("https://localhost"),
        HandleCookies = false,
    });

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

    private async Task<(long DriverId, string Token)> CreateDriverAccountAsync(long? telegramChatId = null)
    {
        using var scope = factory.Services.CreateScope();
        var userManager = scope.ServiceProvider.GetRequiredService<UserManager<AppUser>>();
        var email = $"telegram-{Guid.NewGuid():n}@example.test";
        var user = new AppUser { UserName = email, Email = email, EmailConfirmed = true };
        (await userManager.CreateAsync(user, "Driver#Pass1")).Succeeded.Should().BeTrue();
        (await userManager.AddToRoleAsync(user, RoleNames.Driver)).Succeeded.Should().BeTrue();

        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var driver = new Driver
        {
            UserId = user.Id,
            DisplayName = "Telegram Driver",
            Photo = "drivers/telegram-webhook-test.webp",
            Status = DriverStatus.Active,
            TelegramChatId = telegramChatId,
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
            Plate = $"WH{driver.Id}",
            Seats = 4,
        });
        await db.SaveChangesAsync();

        var token = scope.ServiceProvider.GetRequiredService<TokenService>()
            .CreateAccessToken(user, [RoleNames.Driver]).AccessToken;
        return (driver.Id, token);
    }

    private async Task<TelegramLinkIssueResult> IssueLinkAsync(HttpClient client, string token)
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, "/api/v1/driver/telegram-link");
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        using var response = await client.SendAsync(request);
        response.StatusCode.Should().Be(HttpStatusCode.OK);
        return (await response.Content.ReadFromJsonAsync<TelegramLinkIssueResult>())!;
    }

    private async Task<bool> GetLinkStatusAsync(HttpClient client, string token)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, "/api/v1/driver/telegram-link");
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        using var response = await client.SendAsync(request);
        response.StatusCode.Should().Be(HttpStatusCode.OK);
        return (await response.Content.ReadFromJsonAsync<TelegramLinkStatusResult>())!.Linked;
    }

    private static string StartParameter(TelegramLinkIssueResult link) =>
        QueryHelpers.ParseQuery(new Uri(link.Url).Query)["start"].ToString();

    private async Task<HttpResponseMessage> SendWebhookAsync(
        HttpClient client,
        TelegramUpdate update,
        string secret = WebhookSecret)
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, "/api/v1/telegram/webhook")
        {
            Content = JsonContent.Create(update),
        };
        request.Headers.Add("X-Telegram-Bot-Api-Secret-Token", secret);
        return await client.SendAsync(request);
    }

    private Task<long> SeedRouteAsync() => WithDbAsync(async db =>
    {
        var suffix = Guid.NewGuid().ToString("n");
        var place = new Place { Slug = $"webhook-place-{suffix}", NameEn = "Test Place", Region = "Test" };
        db.Places.Add(place);
        await db.SaveChangesAsync();
        var route = new RouteProduct
        {
            Slug = $"webhook-route-{suffix}",
            TitleEn = "Test Route",
            SummaryEn = "Synthetic Telegram webhook route.",
            Type = RouteType.DayTrip,
            DurationHours = 8,
            DeparturePlaceId = place.Id,
            Published = true,
        };
        db.RouteProducts.Add(route);
        await db.SaveChangesAsync();
        return route.Id;
    });

    private Task<long> CreateBookingAsync(long routeId, DispatchMode mode) => WithMachineAsync(async machine =>
    {
        var booking = new BookingEntity
        {
            RouteProductId = routeId,
            VehicleClassId = 1,
            TravelDate = TravelDate,
            PickupTime = new TimeOnly(10, 0),
            PickupText = "Test pickup",
            Pax = 2,
            ContactName = "Test Traveler",
            ContactEmail = "traveler@example.test",
            ContactPhone = "+995 000 000 000",
            Status = BookingStatus.PendingConfirmation,
            Source = BookingSource.Web,
            PaymentMethod = PaymentMethod.Online,
            DispatchMode = mode,
            PriceSnapshotJson = """{"totalTetri":25000}""",
            TotalTetri = 25000,
        };
        return (await machine.CreateAsync(booking, BookingActor.Traveler)).Id;
    });

    private Task<long> AddOfferAsync(long bookingId, long driverId, long messageId) => WithDbAsync(async db =>
    {
        var offer = new BookingDispatchOffer
        {
            BookingId = bookingId,
            DriverId = driverId,
            TelegramMessageId = messageId,
        };
        db.BookingDispatchOffers.Add(offer);
        await db.SaveChangesAsync();
        return offer.Id;
    });

    private static TelegramUpdate LinkUpdate(long updateId, long chatId, string parameter) => new(
        updateId,
        new TelegramIncomingMessage(1, new TelegramUser(chatId), new TelegramChat(chatId, "private"),
            $"/start {parameter}"),
        null);

    private static TelegramUpdate CallbackUpdate(
        long updateId,
        string callbackId,
        long chatId,
        long messageId,
        long offerId,
        string action) => new(
        updateId,
        null,
        new TelegramCallbackQuery(
            callbackId,
            new TelegramUser(chatId),
            new TelegramIncomingMessage(messageId, null, new TelegramChat(chatId, "private"), null),
            $"offer:{offerId}:{action}"));

    [Fact]
    public async Task IssueLink_ShouldReplacePriorCode_AndStoreOnlyHash()
    {
        var account = await CreateDriverAccountAsync();
        using var client = CreateClient();

        var first = await IssueLinkAsync(client, account.Token);
        var second = await IssueLinkAsync(client, account.Token);

        first.Url.Should().StartWith("https://t.me/etiki_test_bot?start=link_");
        second.Url.Should().NotBe(first.Url);
        var rawCode = StartParameter(second)["link_".Length..];
        await WithDbAsync(async db =>
        {
            var stored = await db.TelegramLinkCodes.SingleAsync(row => row.DriverId == account.DriverId);
            stored.CodeHash.Should().HaveLength(64);
            stored.CodeHash.Should().NotContain(rawCode);
            (await db.TelegramLinkCodes.CountAsync(row => row.DriverId == account.DriverId)).Should().Be(1);
            return 0;
        });
    }

    [Fact]
    public async Task LinkStatus_ShouldFlipToLinked_AfterRedeem()
    {
        var account = await CreateDriverAccountAsync();
        using var client = CreateClient();

        (await GetLinkStatusAsync(client, account.Token)).Should().BeFalse();

        var link = await IssueLinkAsync(client, account.Token);
        using var response = await SendWebhookAsync(
            client, LinkUpdate(90, 70090, StartParameter(link)));

        response.StatusCode.Should().Be(HttpStatusCode.OK);
        (await GetLinkStatusAsync(client, account.Token)).Should().BeTrue();
    }

    [Fact]
    public async Task Webhook_ShouldRejectWrongSecret_WithoutRedeemingLink()
    {
        var account = await CreateDriverAccountAsync();
        using var client = CreateClient();
        var link = await IssueLinkAsync(client, account.Token);

        using var response = await SendWebhookAsync(
            client, LinkUpdate(1, 70001, StartParameter(link)), "wrong-secret");

        response.StatusCode.Should().Be(HttpStatusCode.Unauthorized);
        (await WithDbAsync(db => db.Drivers.SingleAsync(row => row.Id == account.DriverId)))
            .TelegramChatId.Should().BeNull();
        (await WithDbAsync(db => db.TelegramLinkCodes.CountAsync(row => row.DriverId == account.DriverId)))
            .Should().Be(1);
    }

    [Fact]
    public async Task Webhook_ShouldRedeemLinkExactlyOnce_FromPrivateChat()
    {
        var account = await CreateDriverAccountAsync();
        using var client = CreateClient();
        var link = await IssueLinkAsync(client, account.Token);
        var update = LinkUpdate(2, 70002, StartParameter(link));

        using var first = await SendWebhookAsync(client, update);
        using var replay = await SendWebhookAsync(client, update with { UpdateId = 3 });

        first.StatusCode.Should().Be(HttpStatusCode.OK);
        replay.StatusCode.Should().Be(HttpStatusCode.OK);
        (await WithDbAsync(db => db.Drivers.SingleAsync(row => row.Id == account.DriverId)))
            .TelegramChatId.Should().Be(70002);
        (await WithDbAsync(db => db.TelegramLinkCodes.CountAsync(row => row.DriverId == account.DriverId)))
            .Should().Be(0);
        var acknowledgements = factory.Telegram.Deliveries.Select(delivery => delivery.Message.Text).ToList();
        acknowledgements.Should().HaveCount(2);
        acknowledgements[0].Should().Contain("დაკავშირებულია");
        acknowledgements[1].Should().Contain("უკვე გამოყენებულია");
    }

    [Fact]
    public async Task Webhook_ShouldRejectAndConsumeExpiredLink()
    {
        var account = await CreateDriverAccountAsync();
        using var client = CreateClient();
        var link = await IssueLinkAsync(client, account.Token);
        await WithDbAsync(async db =>
        {
            var code = await db.TelegramLinkCodes.SingleAsync(row => row.DriverId == account.DriverId);
            code.ExpiresAtUtc = DateTime.UtcNow.AddMinutes(-1);
            await db.SaveChangesAsync();
            return 0;
        });

        using var response = await SendWebhookAsync(
            client, LinkUpdate(4, 70004, StartParameter(link)));

        response.StatusCode.Should().Be(HttpStatusCode.OK);
        (await WithDbAsync(db => db.Drivers.SingleAsync(row => row.Id == account.DriverId)))
            .TelegramChatId.Should().BeNull();
        (await WithDbAsync(db => db.TelegramLinkCodes.CountAsync(row => row.DriverId == account.DriverId)))
            .Should().Be(0);
        factory.Telegram.Deliveries.Should().ContainSingle()
            .Which.Message.Text.Should().Contain("ვადა გაუვიდა");
    }

    [Fact]
    public async Task Webhook_ShouldRejectChatAlreadyLinkedToAnotherDriver()
    {
        const long occupiedChatId = 70005;
        await CreateDriverAccountAsync(occupiedChatId);
        var account = await CreateDriverAccountAsync();
        using var client = CreateClient();
        var link = await IssueLinkAsync(client, account.Token);

        using var response = await SendWebhookAsync(
            client, LinkUpdate(5, occupiedChatId, StartParameter(link)));

        response.StatusCode.Should().Be(HttpStatusCode.OK);
        (await WithDbAsync(db => db.Drivers.SingleAsync(row => row.Id == account.DriverId)))
            .TelegramChatId.Should().BeNull();
        (await WithDbAsync(db => db.TelegramLinkCodes.CountAsync(row => row.DriverId == account.DriverId)))
            .Should().Be(1, "the driver may retry the still-valid code from their own chat");
        factory.Telegram.Deliveries.Should().ContainSingle()
            .Which.Message.Text.Should().Contain("უკვე დაკავშირებულია");
    }

    [Fact]
    public async Task Webhook_ShouldConfirmOnce_AndAnswerDuplicateFromCurrentState()
    {
        const long chatId = 71001;
        var account = await CreateDriverAccountAsync(chatId);
        var routeId = await SeedRouteAsync();
        var bookingId = await CreateBookingAsync(routeId, DispatchMode.Direct);
        var offerId = await AddOfferAsync(bookingId, account.DriverId, messageId: 501);
        using var client = CreateClient();

        using var first = await SendWebhookAsync(
            client, CallbackUpdate(10, "callback-1", chatId, 501, offerId, "confirm"));
        using var replay = await SendWebhookAsync(
            client, CallbackUpdate(11, "callback-2", chatId, 501, offerId, "confirm"));

        first.StatusCode.Should().Be(HttpStatusCode.OK);
        replay.StatusCode.Should().Be(HttpStatusCode.OK);
        var booking = await WithDbAsync(db => db.Bookings.SingleAsync(row => row.Id == bookingId));
        booking.Status.Should().Be(BookingStatus.Confirmed);
        booking.DriverId.Should().Be(account.DriverId);
        (await WithDbAsync(db => db.BookingStateTransitions.CountAsync(row => row.BookingId == bookingId)))
            .Should().Be(2, "the duplicate callback cannot create a second transition");
        var answers = factory.Telegram.Answers.Select(answer => answer.Text).ToList();
        answers.Should().HaveCount(2);
        answers[0].Should().Contain("დადასტურებულია");
        answers[1].Should().Contain("უკვე დაფიქსირებულია");
        (await WithDbAsync(db => db.OutboxMessages.CountAsync(message =>
            message.Type == OutboxMessageTypes.TelegramOfferStatusChanged
            && EF.Functions.JsonContains(message.PayloadJson, $$"""{"offerId":{{offerId}}}"""))))
            .Should().Be(1);
    }

    [Fact]
    public async Task Webhook_ShouldRejectCallback_FromUnlinkedTelegramUser()
    {
        const long linkedChatId = 72001;
        var account = await CreateDriverAccountAsync(linkedChatId);
        var routeId = await SeedRouteAsync();
        var bookingId = await CreateBookingAsync(routeId, DispatchMode.Direct);
        var offerId = await AddOfferAsync(bookingId, account.DriverId, messageId: 601);
        using var client = CreateClient();

        using var response = await SendWebhookAsync(
            client, CallbackUpdate(20, "callback-unauthorized", 99999, 601, offerId, "confirm"));

        response.StatusCode.Should().Be(HttpStatusCode.OK);
        (await WithDbAsync(db => db.Bookings.SingleAsync(row => row.Id == bookingId)))
            .Status.Should().Be(BookingStatus.PendingConfirmation);
        factory.Telegram.Answers.Should().ContainSingle()
            .Which.Text.Should().Contain("მიუწვდომელია");
    }

    [Fact]
    public async Task Webhook_ShouldKeepCommittedAction_WhenCallbackAnswerFails()
    {
        const long chatId = 72501;
        var account = await CreateDriverAccountAsync(chatId);
        var routeId = await SeedRouteAsync();
        var bookingId = await CreateBookingAsync(routeId, DispatchMode.Direct);
        var offerId = await AddOfferAsync(bookingId, account.DriverId, messageId: 651);
        factory.Telegram.FailNextAnswers(1);
        using var client = CreateClient();

        using var response = await SendWebhookAsync(
            client, CallbackUpdate(25, "callback-answer-fails", chatId, 651, offerId, "confirm"));

        response.StatusCode.Should().Be(HttpStatusCode.OK);
        (await WithDbAsync(db => db.Bookings.SingleAsync(row => row.Id == bookingId)))
            .Status.Should().Be(BookingStatus.Confirmed);
        factory.Telegram.Answers.Should().BeEmpty();
    }

    [Fact]
    public async Task Webhook_ShouldAnswerLoserAlreadyTaken_AfterBroadcastWinnerConfirms()
    {
        const long winnerChat = 73001;
        const long loserChat = 73002;
        var winner = await CreateDriverAccountAsync(winnerChat);
        var loser = await CreateDriverAccountAsync(loserChat);
        var routeId = await SeedRouteAsync();
        var bookingId = await CreateBookingAsync(routeId, DispatchMode.Broadcast);
        var winnerOffer = await AddOfferAsync(bookingId, winner.DriverId, messageId: 701);
        var loserOffer = await AddOfferAsync(bookingId, loser.DriverId, messageId: 702);
        using var client = CreateClient();

        using var won = await SendWebhookAsync(
            client, CallbackUpdate(30, "callback-winner", winnerChat, 701, winnerOffer, "confirm"));
        using var late = await SendWebhookAsync(
            client, CallbackUpdate(31, "callback-loser", loserChat, 702, loserOffer, "confirm"));

        won.StatusCode.Should().Be(HttpStatusCode.OK);
        late.StatusCode.Should().Be(HttpStatusCode.OK);
        var booking = await WithDbAsync(db => db.Bookings.SingleAsync(row => row.Id == bookingId));
        booking.DriverId.Should().Be(winner.DriverId);
        booking.Status.Should().Be(BookingStatus.Confirmed);
        (await WithDbAsync(db => db.BookingDispatchOffers.SingleAsync(row => row.Id == loserOffer)))
            .Status.Should().Be(DispatchOfferStatus.Superseded);
        factory.Telegram.Answers.Last().Text.Should().Contain("უკვე აღებულია");
        (await WithDbAsync(db => db.BookingStateTransitions.CountAsync(row => row.BookingId == bookingId)))
            .Should().Be(2);
    }

    [Fact]
    public async Task Webhook_ShouldDeclineDirectOffer_ThroughStateMachine()
    {
        const long chatId = 74001;
        var account = await CreateDriverAccountAsync(chatId);
        var routeId = await SeedRouteAsync();
        var bookingId = await CreateBookingAsync(routeId, DispatchMode.Direct);
        var offerId = await AddOfferAsync(bookingId, account.DriverId, messageId: 801);
        using var client = CreateClient();

        using var response = await SendWebhookAsync(
            client, CallbackUpdate(40, "callback-decline", chatId, 801, offerId, "decline"));

        response.StatusCode.Should().Be(HttpStatusCode.OK);
        (await WithDbAsync(db => db.Bookings.SingleAsync(row => row.Id == bookingId)))
            .Status.Should().Be(BookingStatus.Declined);
        (await WithDbAsync(db => db.BookingDispatchOffers.SingleAsync(row => row.Id == offerId)))
            .Status.Should().Be(DispatchOfferStatus.Declined);
        factory.Telegram.Answers.Should().ContainSingle()
            .Which.Text.Should().Contain("უარი დაფიქსირდა");
    }
}
