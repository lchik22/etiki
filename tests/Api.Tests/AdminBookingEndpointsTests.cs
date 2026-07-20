using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using Api.Domain;
using Api.Infrastructure;
using Api.Modules.Booking;
using FluentAssertions;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace Api.Tests;

[Collection(PostgresCollection.Name)]
public class AdminBookingEndpointsTests(PostgresApiFactory factory)
{
    private sealed record AuthResult(string AccessToken);

    private sealed record OfferDto(long Id, long DriverId, string Status, string? Note);

    private sealed record TransitionDto(
        string? FromStatus,
        string ToStatus,
        string ActorType,
        long? ActorId,
        string? Note,
        int? RefundTetri);

    private sealed record BookingDto(
        long Id,
        string PublicCode,
        string Status,
        string Source,
        string PaymentMethod,
        string CollectedBy,
        int TotalTetri,
        List<OfferDto> Offers,
        List<TransitionDto> Transitions);

    private sealed record BookingSummaryDto(long Id);

    private sealed record BookingListDto(int Total, List<BookingSummaryDto> Items);

    private sealed record CancelDto(int RefundTetri, BookingDto Booking);

    [Fact]
    public async Task AdminBookings_ShouldRejectAnonymousAndDriverCallers()
    {
        using var client = CreateClient();

        var anonymous = await client.GetAsync("/api/v1/admin/bookings");
        anonymous.StatusCode.Should().Be(HttpStatusCode.Unauthorized);

        var email = $"booking-driver-{Guid.NewGuid():n}@example.test";
        const string password = "Driver#Booking1";
        using (var scope = factory.Services.CreateScope())
        {
            var users = scope.ServiceProvider.GetRequiredService<UserManager<AppUser>>();
            var user = new AppUser
            {
                UserName = email,
                Email = email,
                EmailConfirmed = true,
            };
            (await users.CreateAsync(user, password)).Succeeded.Should().BeTrue();
            (await users.AddToRoleAsync(user, RoleNames.Driver)).Succeeded.Should().BeTrue();
        }

        await AuthorizeAsync(client, email, password);
        var asDriver = await client.GetAsync("/api/v1/admin/bookings");

        asDriver.StatusCode.Should().Be(HttpStatusCode.Forbidden);
    }

    [Fact]
    public async Task ManualBooking_ShouldCreateOfflineBookingAndDispatchThroughOffer()
    {
        var setup = await SeedBookingCatalogAsync();
        using var client = CreateClient();
        await AuthorizeAsAdminAsync(client);

        var response = await CreateManualBookingAsync(client, setup, setup.FirstDriverId);

        response.StatusCode.Should().Be(HttpStatusCode.Created);
        var booking = (await response.Content.ReadFromJsonAsync<BookingDto>())!;
        booking.PublicCode.Should().MatchRegex(@"^GT-\d{4}-\d{6}$");
        booking.Source.Should().Be("manual");
        booking.PaymentMethod.Should().Be("offline");
        booking.CollectedBy.Should().Be("driver");
        booking.Status.Should().Be("pending_confirmation");
        booking.Offers.Should().ContainSingle(offer =>
            offer.DriverId == setup.FirstDriverId && offer.Status == "pending");
        booking.Transitions.Should().ContainSingle(transition =>
            transition.ToStatus == "pending_confirmation"
            && transition.ActorType == "admin"
            && transition.ActorId != null);

        await WithDbAsync(async db =>
        {
            var dispatchRows = await db.OutboxMessages
                .Where(row => row.Type == OutboxMessageTypes.TelegramDispatchOffer)
                .ToListAsync();
            dispatchRows.Should().Contain(row =>
                PayloadId(row.PayloadJson, "offerId") == booking.Offers[0].Id);
        });
    }

    [Fact]
    public async Task BookingBoard_ShouldFilterAndShowTimelineAndOfferStates()
    {
        var setup = await SeedBookingCatalogAsync();
        using var client = CreateClient();
        await AuthorizeAsAdminAsync(client);
        var created = (await (await CreateManualBookingAsync(
            client, setup, setup.FirstDriverId)).Content.ReadFromJsonAsync<BookingDto>())!;

        var response = await client.GetAsync(
            $"/api/v1/admin/bookings?status=pending_confirmation"
            + $"&dateFrom={setup.TravelDate:yyyy-MM-dd}&dateTo={setup.TravelDate:yyyy-MM-dd}");

        response.StatusCode.Should().Be(HttpStatusCode.OK);
        response.Headers.CacheControl!.NoStore.Should().BeTrue();
        var list = (await response.Content.ReadFromJsonAsync<BookingListDto>())!;
        list.Items.Should().Contain(item => item.Id == created.Id);

        var detail = await client.GetFromJsonAsync<BookingDto>(
            $"/api/v1/admin/bookings/{created.Id}");
        detail!.Transitions.Should().ContainSingle();
        detail.Offers.Should().ContainSingle(offer => offer.Status == "pending");
    }

    [Fact]
    public async Task ForceReassign_ShouldRecordSelfTransitionAndReplaceConfirmedOffer()
    {
        var setup = await SeedBookingCatalogAsync();
        using var client = CreateClient();
        await AuthorizeAsAdminAsync(client);
        var created = (await (await CreateManualBookingAsync(
            client, setup, setup.FirstDriverId)).Content.ReadFromJsonAsync<BookingDto>())!;

        await WithMachineAsync(machine => machine.ConfirmOfferAsync(created.Offers.Single().Id));
        var response = await client.PostAsJsonAsync(
            $"/api/v1/admin/bookings/{created.Id}/reassign",
            new { driverId = setup.SecondDriverId });

        response.StatusCode.Should().Be(HttpStatusCode.OK);
        var reassigned = (await response.Content.ReadFromJsonAsync<BookingDto>())!;
        reassigned.Status.Should().Be("confirmed");
        reassigned.Offers.Single(offer => offer.DriverId == setup.FirstDriverId)
            .Status.Should().Be("superseded");
        reassigned.Offers.Single(offer => offer.DriverId == setup.SecondDriverId)
            .Should().Match<OfferDto>(offer =>
                offer.Status == "confirmed" && offer.Note == OfferNotes.AdminReassign);
        reassigned.Transitions.Last().Should().Match<TransitionDto>(transition =>
            transition.FromStatus == "confirmed"
            && transition.ToStatus == "confirmed"
            && transition.ActorType == "admin"
            && transition.Note != null
            && transition.Note.StartsWith("reassign:", StringComparison.Ordinal));

        await WithDbAsync(async db =>
        {
            var emailRows = await db.OutboxMessages
                .Where(row => row.Type == OutboxMessageTypes.EmailDriverDetailsUpdated)
                .ToListAsync();
            var emailCount = emailRows.Count(row =>
                PayloadId(row.PayloadJson, "bookingId") == created.Id);
            emailCount.Should().Be(1);
        });
    }

    [Fact]
    public async Task AdminCancel_ShouldPersistReasonAndRefundOverrideOnTransition()
    {
        var setup = await SeedBookingCatalogAsync();
        using var client = CreateClient();
        await AuthorizeAsAdminAsync(client);
        var created = (await (await CreateManualBookingAsync(
            client, setup, setup.FirstDriverId)).Content.ReadFromJsonAsync<BookingDto>())!;

        var response = await client.PostAsJsonAsync(
            $"/api/v1/admin/bookings/{created.Id}/cancel",
            new
            {
                cause = "traveler",
                reason = "Goodwill cancellation approved by operations",
                refundOverrideTetri = 1234,
            });

        response.StatusCode.Should().Be(HttpStatusCode.OK);
        var cancelled = (await response.Content.ReadFromJsonAsync<CancelDto>())!;
        cancelled.RefundTetri.Should().Be(1234);
        cancelled.Booking.Status.Should().Be("cancelled_by_traveler");
        cancelled.Booking.Offers.Single().Status.Should().Be("expired");
        cancelled.Booking.Transitions.Last().Should().Match<TransitionDto>(transition =>
            transition.ActorType == "admin"
            && transition.Note == "Goodwill cancellation approved by operations"
            && transition.RefundTetri == 1234);

        var replay = await client.PostAsJsonAsync(
            $"/api/v1/admin/bookings/{created.Id}/cancel",
            new
            {
                cause = "traveler",
                reason = "Duplicate request",
                refundOverrideTetri = 2000,
            });
        (await replay.Content.ReadFromJsonAsync<CancelDto>())!.RefundTetri.Should().Be(
            1234, "a retry returns the amount persisted by the original cancellation");
    }

    private async Task<HttpResponseMessage> CreateManualBookingAsync(
        HttpClient client,
        BookingSetup setup,
        long driverId)
    {
        return await client.PostAsJsonAsync("/api/v1/admin/bookings", new
        {
            routeSlug = setup.RouteSlug,
            travelDate = setup.TravelDate,
            pickupTime = "09:00:00",
            pickupText = "Test pickup",
            dropoffText = "Test drop-off",
            vehicleClassCode = "sedan",
            pax = 2,
            addOnCodes = Array.Empty<string>(),
            flightNumber = (string?)null,
            notes = "Traveler requested a quiet ride.",
            adminNotes = "Created from a phone request.",
            contactName = "Manual Traveler",
            contactEmail = "manual@example.test",
            contactPhone = "+995000000000",
            dispatchMode = "direct",
            directDriverId = driverId,
        });
    }

    private async Task<BookingSetup> SeedBookingCatalogAsync()
    {
        return await WithDbAsync(async db =>
        {
            var suffix = Guid.NewGuid().ToString("n")[..8];
            var place = new Place
            {
                Slug = $"admin-booking-place-{suffix}",
                NameEn = "Test departure",
                Region = "Test",
            };
            db.Places.Add(place);
            await db.SaveChangesAsync();

            var route = new RouteProduct
            {
                Slug = $"admin-booking-route-{suffix}",
                TitleEn = "Test manual route",
                SummaryEn = "Synthetic route for admin booking tests.",
                Type = RouteType.Transfer,
                DurationHours = 1,
                DeparturePlaceId = place.Id,
                Published = true,
            };
            db.RouteProducts.Add(route);
            await db.SaveChangesAsync();
            db.PriceMatrixEntries.Add(new PriceMatrixEntry
            {
                RouteProductId = route.Id,
                VehicleClassId = 1,
                PriceTetri = 25_000,
            });

            var firstDriver = NewDriver($"First {suffix}");
            var secondDriver = NewDriver($"Second {suffix}");
            db.Drivers.AddRange(firstDriver, secondDriver);
            await db.SaveChangesAsync();
            db.Vehicles.AddRange(
                NewVehicle(firstDriver.Id, $"AA-{suffix[..3]}"),
                NewVehicle(secondDriver.Id, $"BB-{suffix[..3]}"));
            await db.SaveChangesAsync();

            return new BookingSetup(
                route.Slug,
                DateOnly.FromDateTime(DateTime.UtcNow).AddDays(10),
                firstDriver.Id,
                secondDriver.Id);
        });
    }

    private static Driver NewDriver(string displayName) => new()
    {
        DisplayName = displayName,
        Photo = $"drivers/{Guid.NewGuid():n}.webp",
        Status = DriverStatus.Active,
    };

    private static Vehicle NewVehicle(long driverId, string plate) => new()
    {
        DriverId = driverId,
        VehicleClassId = 1,
        Make = "Test",
        Model = "Sedan",
        Year = 2025,
        Plate = plate,
        Seats = 3,
    };

    private static long? PayloadId(string payloadJson, string propertyName)
    {
        using var payload = JsonDocument.Parse(payloadJson);
        return payload.RootElement.TryGetProperty(propertyName, out var value)
            ? value.GetInt64()
            : null;
    }

    private HttpClient CreateClient() => factory.CreateClient(new()
    {
        BaseAddress = new Uri("https://localhost"),
        HandleCookies = false,
    });

    private static async Task AuthorizeAsAdminAsync(HttpClient client)
        => await AuthorizeAsync(
            client,
            PostgresApiFactory.AdminEmail,
            PostgresApiFactory.AdminPassword);

    private static async Task AuthorizeAsync(HttpClient client, string email, string password)
    {
        var login = await client.PostAsJsonAsync("/api/v1/auth/login", new
        {
            email,
            password,
            turnstileToken = "verified-token",
        });
        login.StatusCode.Should().Be(HttpStatusCode.OK);
        var token = (await login.Content.ReadFromJsonAsync<AuthResult>())!.AccessToken;
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);
    }

    private async Task<T> WithDbAsync<T>(Func<AppDbContext, Task<T>> action)
    {
        using var scope = factory.Services.CreateScope();
        return await action(scope.ServiceProvider.GetRequiredService<AppDbContext>());
    }

    private async Task WithDbAsync(Func<AppDbContext, Task> action)
    {
        using var scope = factory.Services.CreateScope();
        await action(scope.ServiceProvider.GetRequiredService<AppDbContext>());
    }

    private async Task<T> WithMachineAsync<T>(Func<IBookingStateMachine, Task<T>> action)
    {
        using var scope = factory.Services.CreateScope();
        return await action(scope.ServiceProvider.GetRequiredService<IBookingStateMachine>());
    }

    private sealed record BookingSetup(
        string RouteSlug,
        DateOnly TravelDate,
        long FirstDriverId,
        long SecondDriverId);
}
