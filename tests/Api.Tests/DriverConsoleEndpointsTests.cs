using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using Api.Domain;
using Api.Infrastructure;
using Api.Modules.Booking;
using Api.Modules.Payments;
using FluentAssertions;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using BookingEntity = Api.Domain.Booking;

namespace Api.Tests;

[Collection(PostgresCollection.Name)]
public class DriverConsoleEndpointsTests(PostgresApiFactory factory)
{
    private const string Password = "Driver#Console1";

    private sealed record AuthResult(string AccessToken);

    private sealed record DriverSeed(long DriverId, string Email);

    private sealed record TripSummary(long Id, string PublicCode, string Status);

    private sealed record TripList(int Total, int Page, int PageSize, List<TripSummary> Items);

    private sealed record TripDetail(
        long Id,
        string PublicCode,
        string ContactName,
        string ContactEmail,
        string ContactPhone,
        List<TripAddOn> AddOns,
        string PaymentMethod,
        string CollectedBy,
        int TotalTetri);

    private sealed record TripAddOn(string Name, int PriceTetri);

    private sealed record ConfirmedDate(long BookingId, string PublicCode, DateOnly Date);

    private sealed record Availability(
        DateOnly From,
        DateOnly To,
        List<DateOnly> BlockedDates,
        List<ConfirmedDate> ConfirmedTrips);

    private sealed record Profile(
        string DisplayName,
        string? BioEn,
        string[] Languages,
        string? Photo,
        string Status,
        string? Email,
        string? Phone);

    private sealed record Earning(
        long BookingId,
        string Status,
        string CollectedBy,
        decimal CommissionPct,
        int GrossTetri,
        int CommissionTetri,
        int NetTetri,
        string PayoutStatus,
        long? PayoutId,
        DateOnly? PayoutPeriodFrom,
        DateOnly? PayoutPeriodTo);

    private sealed record Earnings(
        int Total,
        int TotalGrossTetri,
        int TotalCommissionTetri,
        int TotalNetTetri,
        int UnassignedNetTetri,
        int PendingNetTetri,
        int PaidNetTetri,
        List<Earning> Items);

    [Fact]
    public async Task Trips_ShouldExposeOnlyAuthenticatedDriversBookings()
    {
        var driver = await CreateDriverAsync();
        var otherDriver = await CreateDriverAsync();
        var routeId = await CreateRouteAsync();
        var ownBooking = await CreateConfirmedBookingAsync(
            driver.DriverId,
            routeId,
            DateOnly.FromDateTime(DateTime.UtcNow).AddDays(30));
        var otherBooking = await CreateConfirmedBookingAsync(
            otherDriver.DriverId,
            routeId,
            DateOnly.FromDateTime(DateTime.UtcNow).AddDays(31));
        using var client = await CreateDriverClientAsync(driver);

        var listResponse = await client.GetAsync("/api/v1/driver/trips?scope=upcoming&page=1&pageSize=20");

        listResponse.StatusCode.Should().Be(HttpStatusCode.OK);
        listResponse.Headers.CacheControl?.NoStore.Should().BeTrue();
        var list = (await listResponse.Content.ReadFromJsonAsync<TripList>())!;
        list.Items.Should().ContainSingle(item => item.Id == ownBooking);
        list.Items.Should().NotContain(item => item.Id == otherBooking);

        var detail = await client.GetAsync($"/api/v1/driver/trips/{ownBooking}");
        detail.StatusCode.Should().Be(HttpStatusCode.OK);
        var ownDetail = (await detail.Content.ReadFromJsonAsync<TripDetail>())!;
        ownDetail.ContactName.Should().Be("Test Traveler");
        ownDetail.ContactEmail.Should().Contain("@example.test");
        ownDetail.ContactPhone.Should().Be("+995 000 000 000");
        ownDetail.PaymentMethod.Should().Be("online");
        ownDetail.CollectedBy.Should().Be("platform");
        ownDetail.TotalTetri.Should().Be(20_000);

        var forbiddenDetail = await client.GetAsync($"/api/v1/driver/trips/{otherBooking}");
        forbiddenDetail.StatusCode.Should().Be(HttpStatusCode.NotFound);
    }

    [Fact]
    public async Task Availability_ShouldBlockAndUnblockOpenDate_Idempotently()
    {
        var driver = await CreateDriverAsync();
        using var client = await CreateDriverClientAsync(driver);
        var date = DateOnly.FromDateTime(DateTime.UtcNow).AddDays(45);

        (await client.PutAsync($"/api/v1/driver/availability/{date:yyyy-MM-dd}", null))
            .StatusCode.Should().Be(HttpStatusCode.NoContent);
        (await client.PutAsync($"/api/v1/driver/availability/{date:yyyy-MM-dd}", null))
            .StatusCode.Should().Be(HttpStatusCode.NoContent);

        var calendar = await client.GetFromJsonAsync<Availability>(
            $"/api/v1/driver/availability?from={date.AddDays(-1):yyyy-MM-dd}&to={date.AddDays(1):yyyy-MM-dd}");
        calendar!.BlockedDates.Should().ContainSingle().Which.Should().Be(date);

        (await client.DeleteAsync($"/api/v1/driver/availability/{date:yyyy-MM-dd}"))
            .StatusCode.Should().Be(HttpStatusCode.NoContent);
        (await client.DeleteAsync($"/api/v1/driver/availability/{date:yyyy-MM-dd}"))
            .StatusCode.Should().Be(HttpStatusCode.NoContent);

        calendar = await client.GetFromJsonAsync<Availability>(
            $"/api/v1/driver/availability?from={date:yyyy-MM-dd}&to={date:yyyy-MM-dd}");
        calendar!.BlockedDates.Should().BeEmpty();
    }

    [Fact]
    public async Task Availability_ShouldRefuseBlock_WhenDriverHasConfirmedTrip()
    {
        var driver = await CreateDriverAsync();
        var routeId = await CreateRouteAsync();
        var date = DateOnly.FromDateTime(DateTime.UtcNow).AddDays(50);
        var bookingId = await CreateConfirmedBookingAsync(driver.DriverId, routeId, date);
        using var client = await CreateDriverClientAsync(driver);

        var response = await client.PutAsync(
            $"/api/v1/driver/availability/{date:yyyy-MM-dd}",
            null);

        response.StatusCode.Should().Be(HttpStatusCode.Conflict);
        (await response.Content.ReadAsStringAsync()).Should().Contain("Contact operations");
        var calendar = await client.GetFromJsonAsync<Availability>(
            $"/api/v1/driver/availability?from={date:yyyy-MM-dd}&to={date:yyyy-MM-dd}");
        calendar!.BlockedDates.Should().BeEmpty();
        calendar.ConfirmedTrips.Should().ContainSingle(item => item.BookingId == bookingId);
    }

    [Fact]
    public async Task Confirm_ShouldDeclineOffer_WhenDriverBlockedDateAfterDispatch()
    {
        var driver = await CreateDriverAsync();
        var routeId = await CreateRouteAsync();
        var date = DateOnly.FromDateTime(DateTime.UtcNow).AddDays(55);
        var bookingId = await CreateBookingAsync(routeId, date, PaymentMethod.Online, 20_000);
        var offerId = await AddOfferAsync(bookingId, driver.DriverId);
        await AddAvailabilityBlockAsync(driver.DriverId, date);

        OfferActionResult result;
        await using (var scope = factory.Services.CreateAsyncScope())
        {
            var machine = scope.ServiceProvider.GetRequiredService<IBookingStateMachine>();
            result = await machine.ConfirmOfferAsync(offerId);
        }

        result.Should().Be(OfferActionResult.DateUnavailable);
        await using var verifyScope = factory.Services.CreateAsyncScope();
        var db = verifyScope.ServiceProvider.GetRequiredService<AppDbContext>();
        var offer = await db.BookingDispatchOffers.SingleAsync(item => item.Id == offerId);
        offer.Status.Should().Be(DispatchOfferStatus.Declined);
        offer.DeclineReason.Should().Be(OfferDeclineReasons.AvailabilityConflict);
        (await db.Bookings.SingleAsync(item => item.Id == bookingId)).Status
            .Should().Be(BookingStatus.Declined);
    }

    [Fact]
    public async Task BlockAndConfirmRace_ShouldCommitExactlyOneScheduleOccupant()
    {
        var driver = await CreateDriverAsync();
        var routeId = await CreateRouteAsync();
        var date = DateOnly.FromDateTime(DateTime.UtcNow).AddDays(58);
        var bookingId = await CreateBookingAsync(routeId, date, PaymentMethod.Online, 20_000);
        var offerId = await AddOfferAsync(bookingId, driver.DriverId);
        using var client = await CreateDriverClientAsync(driver);

        var blockTask = client.PutAsync($"/api/v1/driver/availability/{date:yyyy-MM-dd}", null);
        var confirmTask = Task.Run(async () =>
        {
            await using var scope = factory.Services.CreateAsyncScope();
            return await scope.ServiceProvider
                .GetRequiredService<IBookingStateMachine>()
                .ConfirmOfferAsync(offerId);
        });
        await Task.WhenAll(blockTask, confirmTask);
        var blockResponse = await blockTask;
        var confirmResult = await confirmTask;

        await using var verifyScope = factory.Services.CreateAsyncScope();
        var db = verifyScope.ServiceProvider.GetRequiredService<AppDbContext>();
        var booking = await db.Bookings.SingleAsync(item => item.Id == bookingId);
        var isBlocked = await db.DriverAvailabilityBlocks.AnyAsync(
            item => item.DriverId == driver.DriverId && item.Date == date);
        (booking.Status == BookingStatus.Confirmed).Should().Be(!isBlocked);
        if (booking.Status == BookingStatus.Confirmed)
        {
            blockResponse.StatusCode.Should().Be(HttpStatusCode.Conflict);
            confirmResult.Should().Be(OfferActionResult.Confirmed);
        }
        else
        {
            blockResponse.StatusCode.Should().Be(HttpStatusCode.NoContent);
            confirmResult.Should().Be(OfferActionResult.DateUnavailable);
        }
    }

    [Fact]
    public async Task Profile_ShouldUpdateOnlyDriverOwnedFields()
    {
        var driver = await CreateDriverAsync(commissionPct: 17.5m, photo: "drivers/original.webp");
        var otherDriver = await CreateDriverAsync();
        using var client = await CreateDriverClientAsync(driver);

        var response = await client.PutAsJsonAsync("/api/v1/driver/profile", new
        {
            displayName = "Updated Driver",
            bioEn = "Updated English biography.",
            languages = new[] { "ka", "en", "KA" },
            photo = "drivers/attempted.webp",
            commissionPctOverride = 0,
            status = "suspended",
        });

        response.StatusCode.Should().Be(HttpStatusCode.OK);
        var profile = (await response.Content.ReadFromJsonAsync<Profile>())!;
        profile.DisplayName.Should().Be("Updated Driver");
        profile.Languages.Should().Equal("ka", "en");
        profile.Photo.Should().Be("drivers/original.webp");
        profile.Status.Should().Be("active");
        profile.Email.Should().Be(driver.Email);

        await using var scope = factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var saved = await db.Drivers.SingleAsync(item => item.Id == driver.DriverId);
        saved.CommissionPctOverride.Should().Be(17.5m);
        saved.Photo.Should().Be("drivers/original.webp");
        saved.Status.Should().Be(DriverStatus.Active);
        (await db.Drivers.SingleAsync(item => item.Id == otherDriver.DriverId)).DisplayName
            .Should().NotBe("Updated Driver");

        var invalid = await client.PutAsJsonAsync("/api/v1/driver/profile", new
        {
            displayName = "   ",
            bioEn = (string?)null,
            languages = Array.Empty<string>(),
        });
        invalid.StatusCode.Should().Be(HttpStatusCode.BadRequest);
    }

    [Fact]
    public async Task Earnings_ShouldUseSnapshots_AndShowNegativeOfflineNet()
    {
        var driver = await CreateDriverAsync(commissionPct: 12.5m);
        var routeId = await CreateRouteAsync();
        var firstDate = DateOnly.FromDateTime(DateTime.UtcNow).AddDays(-20);
        var online = await CreateConfirmedBookingAsync(
            driver.DriverId,
            routeId,
            firstDate,
            PaymentMethod.Online,
            10_005,
            complete: true);
        var offline = await CreateConfirmedBookingAsync(
            driver.DriverId,
            routeId,
            firstDate.AddDays(1),
            PaymentMethod.Offline,
            10_005,
            complete: true);
        using var client = await CreateDriverClientAsync(driver);

        var response = await client.GetAsync("/api/v1/driver/earnings?page=1&pageSize=20");

        response.StatusCode.Should().Be(HttpStatusCode.OK);
        var earnings = (await response.Content.ReadFromJsonAsync<Earnings>())!;
        earnings.Total.Should().Be(2);
        earnings.TotalGrossTetri.Should().Be(20_010);
        earnings.TotalCommissionTetri.Should().Be(2_502);
        earnings.TotalNetTetri.Should().Be(7_503);
        earnings.Items.Single(item => item.BookingId == online).Should().BeEquivalentTo(new
        {
            CollectedBy = "platform",
            CommissionPct = 12.5m,
            GrossTetri = 10_005,
            CommissionTetri = 1_251,
            NetTetri = 8_754,
        });
        earnings.Items.Single(item => item.BookingId == offline).Should().BeEquivalentTo(new
        {
            CollectedBy = "driver",
            CommissionPct = 12.5m,
            GrossTetri = 10_005,
            CommissionTetri = 1_251,
            NetTetri = -1_251,
        });
    }

    [Fact]
    public async Task Earnings_ShouldEarnOnRetainedRevenue_ForPenalisedCancellations()
    {
        var driver = await CreateDriverAsync(commissionPct: 10m);
        var routeId = await CreateRouteAsync();
        var baseDate = DateOnly.FromDateTime(DateTime.UtcNow).AddDays(-30);

        // A completed trip earns on its full price.
        var completed = await CreateConfirmedBookingAsync(
            driver.DriverId, routeId, baseDate, PaymentMethod.Online, 10_000, complete: true);
        // A traveler cancellation earns on the non-refunded remainder.
        var partiallyCancelled = await CreateConfirmedBookingAsync(
            driver.DriverId, routeId, baseDate.AddDays(1), PaymentMethod.Online, 10_000);
        await CancelByTravelerAsync(partiallyCancelled, refundTetri: 4_000);
        // An offline cancellation retains the commission as a negative net.
        var offlineCancelled = await CreateConfirmedBookingAsync(
            driver.DriverId, routeId, baseDate.AddDays(2), PaymentMethod.Offline, 10_000);
        await CancelByTravelerAsync(offlineCancelled, refundTetri: 4_000);
        // A fully refunded cancellation retains nothing and is excluded.
        var fullyRefunded = await CreateConfirmedBookingAsync(
            driver.DriverId, routeId, baseDate.AddDays(3), PaymentMethod.Online, 10_000);
        await CancelByTravelerAsync(fullyRefunded, refundTetri: 10_000);

        using var client = await CreateDriverClientAsync(driver);

        var response = await client.GetAsync("/api/v1/driver/earnings?page=1&pageSize=20");

        response.StatusCode.Should().Be(HttpStatusCode.OK);
        var earnings = (await response.Content.ReadFromJsonAsync<Earnings>())!;
        earnings.Items.Should().NotContain(item => item.BookingId == fullyRefunded);
        earnings.Total.Should().Be(3);
        earnings.Items.Single(item => item.BookingId == completed).Should().BeEquivalentTo(new
        {
            Status = "completed",
            CollectedBy = "platform",
            GrossTetri = 10_000,
            CommissionTetri = 1_000,
            NetTetri = 9_000,
        });
        earnings.Items.Single(item => item.BookingId == partiallyCancelled).Should().BeEquivalentTo(new
        {
            Status = "cancelled_by_traveler",
            CollectedBy = "platform",
            GrossTetri = 6_000,
            CommissionTetri = 600,
            NetTetri = 5_400,
        });
        earnings.Items.Single(item => item.BookingId == offlineCancelled).Should().BeEquivalentTo(new
        {
            Status = "cancelled_by_traveler",
            CollectedBy = "driver",
            GrossTetri = 6_000,
            CommissionTetri = 600,
            NetTetri = -600,
        });
        // Summary totals sum the visible lines (D-041).
        earnings.TotalGrossTetri.Should().Be(22_000);
        earnings.TotalCommissionTetri.Should().Be(2_200);
        earnings.TotalNetTetri.Should().Be(13_800);
    }

    [Fact]
    public async Task WeeklyPayout_ShouldBeRetrySafe_AndPreserveSignedEarningLines()
    {
        var offlineDriver = await CreateDriverAsync(commissionPct: 12.5m);
        var cancellationDriver = await CreateDriverAsync(commissionPct: 10m);
        var routeId = await CreateRouteAsync();
        var travelDate = DateOnly.FromDateTime(DateTime.UtcNow).AddDays(-40);
        var offlineBooking = await CreateConfirmedBookingAsync(
            offlineDriver.DriverId,
            routeId,
            travelDate,
            PaymentMethod.Offline,
            10_005,
            complete: true);
        var cancelledBooking = await CreateConfirmedBookingAsync(
            cancellationDriver.DriverId,
            routeId,
            travelDate.AddDays(1),
            PaymentMethod.Online,
            10_000);
        await CancelByTravelerAsync(cancelledBooking, refundTetri: 4_000);

        var executionTime = NextMondayExecutionTime();
        await using (var scope = factory.Services.CreateAsyncScope())
        {
            var generator = new PayoutGenerationService(
                scope.ServiceProvider.GetRequiredService<AppDbContext>(),
                new FixedTimeProvider(executionTime),
                NullLogger<PayoutGenerationService>.Instance);
            await generator.GeneratePreviousWeekAsync();
        }
        await using (var scope = factory.Services.CreateAsyncScope())
        {
            var generator = new PayoutGenerationService(
                scope.ServiceProvider.GetRequiredService<AppDbContext>(),
                new FixedTimeProvider(executionTime),
                NullLogger<PayoutGenerationService>.Instance);
            await generator.GeneratePreviousWeekAsync();
        }

        long offlinePayoutId;
        await using (var scope = factory.Services.CreateAsyncScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            var offlinePayout = await db.Payouts
                .Include(payout => payout.Items)
                .SingleAsync(payout => payout.DriverId == offlineDriver.DriverId);
            offlinePayoutId = offlinePayout.Id;
            offlinePayout.TotalTetri.Should().Be(-1_251);
            offlinePayout.Items.Should().ContainSingle().Which.Should().BeEquivalentTo(new
            {
                BookingId = offlineBooking,
                GrossTetri = 10_005,
                CommissionTetri = 1_251,
                NetTetri = -1_251,
            });

            var cancellationPayout = await db.Payouts
                .Include(payout => payout.Items)
                .SingleAsync(payout => payout.DriverId == cancellationDriver.DriverId);
            cancellationPayout.TotalTetri.Should().Be(5_400);
            cancellationPayout.Items.Should().ContainSingle().Which.Should().BeEquivalentTo(new
            {
                BookingId = cancelledBooking,
                GrossTetri = 6_000,
                CommissionTetri = 600,
                NetTetri = 5_400,
            });
        }

        using var client = await CreateDriverClientAsync(offlineDriver);
        var earnings = await client.GetFromJsonAsync<Earnings>(
            "/api/v1/driver/earnings?page=1&pageSize=20");
        earnings!.PendingNetTetri.Should().Be(-1_251);
        earnings.PaidNetTetri.Should().Be(0);
        var earning = earnings.Items.Single(item => item.BookingId == offlineBooking);
        var executionDate = DateOnly.FromDateTime(
            TimeZoneInfo.ConvertTime(executionTime, TbilisiTime.Zone).DateTime);
        earning.PayoutStatus.Should().Be("pending");
        earning.PayoutId.Should().Be(offlinePayoutId);
        earning.PayoutPeriodFrom.Should().Be(executionDate.AddDays(-7));
        earning.PayoutPeriodTo.Should().Be(executionDate.AddDays(-1));

        using var admin = CreateClient();
        var login = await admin.PostAsJsonAsync("/api/v1/auth/login", new
        {
            email = PostgresApiFactory.AdminEmail,
            password = PostgresApiFactory.AdminPassword,
            turnstileToken = "verified-token",
        });
        var token = (await login.Content.ReadFromJsonAsync<AuthResult>())!.AccessToken;
        admin.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);
        (await admin.PostAsJsonAsync(
            $"/api/v1/admin/payouts/{offlinePayoutId}/mark-paid",
            new { bankReference = "PAYOUT-STATUS-TEST" }))
            .StatusCode.Should().Be(HttpStatusCode.OK);

        earnings = await client.GetFromJsonAsync<Earnings>(
            "/api/v1/driver/earnings?page=1&pageSize=20");
        earnings!.PendingNetTetri.Should().Be(0);
        earnings.PaidNetTetri.Should().Be(-1_251);
        earnings.Items.Single(item => item.BookingId == offlineBooking).PayoutStatus
            .Should().Be("paid");
    }

    [Fact]
    public async Task DriverEndpoints_ShouldRequireDriverRole()
    {
        using var anonymous = CreateClient();
        (await anonymous.GetAsync("/api/v1/driver/profile"))
            .StatusCode.Should().Be(HttpStatusCode.Unauthorized);

        using var admin = CreateClient();
        var login = await admin.PostAsJsonAsync("/api/v1/auth/login", new
        {
            email = PostgresApiFactory.AdminEmail,
            password = PostgresApiFactory.AdminPassword,
            turnstileToken = "verified-token",
        });
        var token = (await login.Content.ReadFromJsonAsync<AuthResult>())!.AccessToken;
        admin.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);
        (await admin.GetAsync("/api/v1/driver/profile"))
            .StatusCode.Should().Be(HttpStatusCode.Forbidden);
    }

    private HttpClient CreateClient() => factory.CreateClient(new WebApplicationFactoryClientOptions
    {
        BaseAddress = new Uri("https://localhost"),
        HandleCookies = false,
    });

    private async Task<HttpClient> CreateDriverClientAsync(DriverSeed driver)
    {
        var client = CreateClient();
        var login = await client.PostAsJsonAsync("/api/v1/auth/login", new
        {
            email = driver.Email,
            password = Password,
            turnstileToken = "verified-token",
        });
        login.StatusCode.Should().Be(HttpStatusCode.OK);
        var token = (await login.Content.ReadFromJsonAsync<AuthResult>())!.AccessToken;
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);
        return client;
    }

    private async Task<DriverSeed> CreateDriverAsync(
        decimal? commissionPct = null,
        string? photo = "drivers/console-test.webp")
    {
        var suffix = Guid.NewGuid().ToString("n");
        var email = $"driver-console-{suffix}@example.test";
        await using var scope = factory.Services.CreateAsyncScope();
        var userManager = scope.ServiceProvider.GetRequiredService<UserManager<AppUser>>();
        var user = new AppUser
        {
            UserName = email,
            Email = email,
            EmailConfirmed = true,
            PhoneNumber = "+995 000 000 001",
        };
        (await userManager.CreateAsync(user, Password)).Succeeded.Should().BeTrue();
        (await userManager.AddToRoleAsync(user, RoleNames.Driver)).Succeeded.Should().BeTrue();

        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var driver = new Driver
        {
            UserId = user.Id,
            DisplayName = $"Console Driver {suffix}"[..31],
            BioEn = "Original biography.",
            Languages = ["ka"],
            Photo = photo,
            CommissionPctOverride = commissionPct,
            Status = DriverStatus.Active,
        };
        db.Drivers.Add(driver);
        await db.SaveChangesAsync();
        return new DriverSeed(driver.Id, email);
    }

    private async Task<long> CreateRouteAsync()
    {
        var suffix = Guid.NewGuid().ToString("n");
        await using var scope = factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var route = new RouteProduct
        {
            Slug = $"driver-console-route-{suffix}",
            TitleEn = "Driver Console Test Route",
            SummaryEn = "Synthetic route for driver console tests.",
            Type = RouteType.Transfer,
            DurationHours = 2,
            DeparturePlace = new Place
            {
                Slug = $"driver-console-place-{suffix}",
                NameEn = "Driver Console Test Place",
                Region = "Test",
            },
            Published = true,
        };
        db.RouteProducts.Add(route);
        await db.SaveChangesAsync();
        return route.Id;
    }

    private async Task<long> CreateConfirmedBookingAsync(
        long driverId,
        long routeId,
        DateOnly date,
        PaymentMethod paymentMethod = PaymentMethod.Online,
        int totalTetri = 20_000,
        bool complete = false)
    {
        var bookingId = await CreateBookingAsync(routeId, date, paymentMethod, totalTetri);
        var offerId = await AddOfferAsync(bookingId, driverId);
        await using (var scope = factory.Services.CreateAsyncScope())
        {
            var machine = scope.ServiceProvider.GetRequiredService<IBookingStateMachine>();
            (await machine.ConfirmOfferAsync(offerId)).Should().Be(OfferActionResult.Confirmed);
        }

        if (complete)
        {
            await using var scope = factory.Services.CreateAsyncScope();
            var machine = scope.ServiceProvider.GetRequiredService<IBookingStateMachine>();
            (await machine.CompleteAsync(bookingId, BookingActor.System)).Should().BeTrue();
        }

        return bookingId;
    }

    private async Task CancelByTravelerAsync(long bookingId, int refundTetri)
    {
        await using var scope = factory.Services.CreateAsyncScope();
        var machine = scope.ServiceProvider.GetRequiredService<IBookingStateMachine>();
        // An admin override fixes the refund so the retained remainder is deterministic.
        var result = await machine.CancelByTravelerAsync(
            bookingId,
            BookingActor.ForAdmin(1),
            note: "test",
            refundOverrideTetri: refundTetri);
        result.Outcome.Should().Be(BookingCancelOutcome.Cancelled);
    }

    private async Task<long> CreateBookingAsync(
        long routeId,
        DateOnly date,
        PaymentMethod paymentMethod,
        int totalTetri)
    {
        await using var scope = factory.Services.CreateAsyncScope();
        var machine = scope.ServiceProvider.GetRequiredService<IBookingStateMachine>();
        var booking = new BookingEntity
        {
            RouteProductId = routeId,
            VehicleClassId = 1,
            TravelDate = date,
            PickupTime = new TimeOnly(9, 0),
            PickupText = "Test hotel lobby",
            DropoffText = "Test destination",
            Pax = 2,
            FlightNumber = "TEST123",
            Notes = "Test traveler note",
            ContactName = "Test Traveler",
            ContactEmail = $"traveler-{Guid.NewGuid():n}@example.test",
            ContactPhone = "+995 000 000 000",
            Status = BookingStatus.PendingConfirmation,
            Source = BookingSource.Web,
            PaymentMethod = paymentMethod,
            DispatchMode = DispatchMode.Direct,
            PriceSnapshotJson = $$"""{"totalTetri":{{totalTetri}}}""",
            TotalTetri = totalTetri,
        };
        return (await machine.CreateAsync(booking, BookingActor.Traveler)).Id;
    }

    private async Task<long> AddOfferAsync(long bookingId, long driverId)
    {
        await using var scope = factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var offer = new BookingDispatchOffer
        {
            BookingId = bookingId,
            DriverId = driverId,
        };
        db.BookingDispatchOffers.Add(offer);
        await db.SaveChangesAsync();
        return offer.Id;
    }

    private async Task AddAvailabilityBlockAsync(long driverId, DateOnly date)
    {
        await using var scope = factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        db.DriverAvailabilityBlocks.Add(new DriverAvailabilityBlock
        {
            DriverId = driverId,
            Date = date,
        });
        await db.SaveChangesAsync();
    }

    private static DateTimeOffset NextMondayExecutionTime()
    {
        var localToday = DateOnly.FromDateTime(
            TimeZoneInfo.ConvertTime(DateTimeOffset.UtcNow, TbilisiTime.Zone).DateTime);
        var daysSinceMonday = ((int)localToday.DayOfWeek + 6) % 7;
        var nextMonday = localToday.AddDays(7 - daysSinceMonday);
        return new DateTimeOffset(
            TbilisiTime.ToUtc(nextMonday, new TimeOnly(0, 30)),
            TimeSpan.Zero);
    }

    private sealed class FixedTimeProvider(DateTimeOffset now) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => now;
    }
}
