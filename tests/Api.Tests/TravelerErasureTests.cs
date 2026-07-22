using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using Api.Domain;
using Api.Infrastructure;
using Api.Infrastructure.Outbox;
using Api.Modules.Booking;
using Api.Modules.Compliance;
using Api.Modules.Identity;
using Api.Modules.Reviews;
using FluentAssertions;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using BookingEntity = Api.Domain.Booking;

namespace Api.Tests;

[Collection(PostgresCollection.Name)]
public class TravelerErasureTests(PostgresApiFactory factory)
{
    private record AuthUser(long Id, string Email, string[] Roles);

    private record AuthResult(string AccessToken, DateTime ExpiresAtUtc, AuthUser User);

    private record ErasureResponse(
        long Id,
        int AccountCount,
        int BookingCount,
        int ReviewCount,
        int CustomTripRequestCount,
        int ConsentRecordCount,
        int EmailLogCount,
        DateTime AtUtc);

    private sealed record ErasureFixture(
        string Email,
        string Password,
        string PersonalMarker,
        long UserId,
        long BookingId,
        long PaymentId,
        long RefundId,
        long PaymentEventId,
        long PayoutId,
        long PayoutItemId,
        long ReviewId,
        long CustomTripRequestId,
        string PublicCode,
        string PriceSnapshotJson,
        string PaymentEventPayload,
        string ManageToken,
        string ReviewToken);

    [Fact]
    public async Task Erase_ShouldRemoveTravelerPii_AndRetainFinancialRecords()
    {
        var fixture = await SeedCompleteTravelerRecordAsync();
        using var admin = await CreateAdminClientAsync();

        var response = await admin.PostAsJsonAsync(
            "/api/v1/admin/compliance/traveler-erasures",
            new { fixture.Email });

        response.StatusCode.Should().Be(HttpStatusCode.OK);
        var result = await response.Content.ReadFromJsonAsync<ErasureResponse>();
        result.Should().NotBeNull();
        result!.AccountCount.Should().Be(1);
        result.BookingCount.Should().Be(1);
        result.ReviewCount.Should().Be(1);
        result.CustomTripRequestCount.Should().Be(1);
        result.ConsentRecordCount.Should().Be(2);
        result.EmailLogCount.Should().Be(2);

        await WithDbAsync(async db =>
        {
            var booking = await db.Bookings.SingleAsync(row => row.Id == fixture.BookingId);
            booking.PersonalDataErasedAtUtc.Should().NotBeNull();
            booking.ContactEmail.Should().Be($"erased-booking-{booking.Id}@example.invalid");
            booking.ContactName.Should().Be("Erased");
            booking.ContactPhone.Should().Be("Erased");
            booking.PickupText.Should().Be("Erased");
            booking.DropoffText.Should().BeNull();
            booking.FlightNumber.Should().BeNull();
            booking.Notes.Should().BeNull();
            booking.AdminNotes.Should().BeNull();
            booking.PublicCode.Should().Be(fixture.PublicCode);
            booking.PriceSnapshotJson.Should().Be(fixture.PriceSnapshotJson);
            booking.TotalTetri.Should().Be(50_000);
            booking.Status.Should().Be(BookingStatus.Completed);

            var payment = await db.Payments.SingleAsync(row => row.Id == fixture.PaymentId);
            payment.BookingId.Should().Be(fixture.BookingId);
            payment.AmountTetri.Should().Be(50_000);
            payment.Status.Should().Be(PaymentStatus.Captured);
            (await db.Refunds.SingleAsync(row => row.Id == fixture.RefundId))
                .AmountTetri.Should().Be(5_000);
            (await db.Payouts.SingleAsync(row => row.Id == fixture.PayoutId))
                .TotalTetri.Should().Be(40_000);
            var payoutItem = await db.PayoutItems.SingleAsync(row => row.Id == fixture.PayoutItemId);
            payoutItem.BookingId.Should().Be(fixture.BookingId);
            payoutItem.NetTetri.Should().Be(40_000);

            var paymentEvent = await db.PaymentEvents.SingleAsync(
                row => row.Id == fixture.PaymentEventId);
            paymentEvent.RawPayloadJson.Should().Be(fixture.PaymentEventPayload);
            paymentEvent.RawPayloadJson.Should().Contain(fixture.Email);

            var review = await db.Reviews.SingleAsync(row => row.Id == fixture.ReviewId);
            review.Rating.Should().Be(5);
            review.Text.Should().BeEmpty();
            (await db.BookingStateTransitions
                    .Where(row => row.BookingId == fixture.BookingId)
                    .ToListAsync())
                .Should().OnlyContain(row => row.Note == null);

            var customTrip = await db.CustomTripRequests.SingleAsync(
                row => row.Id == fixture.CustomTripRequestId);
            customTrip.Email.Should().EndWith("@example.invalid");
            customTrip.Name.Should().Be("Erased");
            customTrip.Phone.Should().Be("Erased");
            customTrip.Description.Should().BeEmpty();
            customTrip.DateFrom.Should().BeNull();
            customTrip.DateTo.Should().BeNull();
            customTrip.Pax.Should().BeNull();
            customTrip.BudgetTetri.Should().BeNull();

            var consents = await db.ConsentRecords
                .Where(row => row.BookingId == fixture.BookingId)
                .ToListAsync();
            consents.Should().HaveCount(2)
                .And.OnlyContain(row =>
                    row.SubjectEmail == $"ERASED-BOOKING-{fixture.BookingId}@EXAMPLE.INVALID");
            consents.Select(row => row.PolicyVersion).Should().OnlyContain(version => version == "test-v1");

            var emailLogs = await db.EmailLogs
                .Where(row => row.BookingId == fixture.BookingId || row.Template == "account-test")
                .ToListAsync();
            emailLogs.Should().HaveCount(2)
                .And.OnlyContain(row => row.To.EndsWith("@example.invalid", StringComparison.Ordinal));

            (await db.Users.AnyAsync(user => user.NormalizedEmail == fixture.Email.ToUpperInvariant()))
                .Should().BeFalse();
            var account = await db.Users.SingleAsync(user => user.Id == fixture.UserId);
            account.Email.Should().Be($"erased-user-{fixture.UserId}@example.invalid");
            account.PasswordHash.Should().BeNull();
            account.LockoutEnd.Should().NotBeNull();
            (await db.RefreshTokens.AnyAsync(token => token.UserId == fixture.UserId))
                .Should().BeFalse();
            (await db.UserRoles.AnyAsync(role => role.UserId == fixture.UserId))
                .Should().BeFalse();

            var historicalAudit = await db.AuditLog
                .Where(entry =>
                    (entry.Entity == nameof(CustomTripRequest)
                        && entry.EntityId == fixture.CustomTripRequestId)
                    || (entry.Entity == nameof(Review)
                        && entry.EntityId == fixture.ReviewId))
                .ToListAsync();
            historicalAudit.Should().NotBeEmpty();
            historicalAudit.Should().OnlyContain(entry =>
                !entry.DiffJson.Contains(fixture.Email, StringComparison.OrdinalIgnoreCase)
                && !entry.DiffJson.Contains(fixture.PersonalMarker, StringComparison.Ordinal));

            var erasure = await db.TravelerErasures.SingleAsync(row => row.Id == result.Id);
            erasure.ExecutedByUserId.Should().Be(await PostgresApiFactoryAdminIdAsync(db));
            var erasureAudit = await db.AuditLog.SingleAsync(entry =>
                entry.Entity == nameof(TravelerErasure)
                && entry.EntityId == erasure.Id
                && entry.Action == AuditAction.Created);
            erasureAudit.DiffJson.Should().NotContain(fixture.Email);

            var bookingOutbox = (await db.OutboxMessages.ToListAsync())
                .Where(message => HasBookingId(message.PayloadJson, fixture.BookingId))
                .ToList();
            bookingOutbox.Should().NotBeEmpty();
            bookingOutbox.Should().OnlyContain(message =>
                !message.PayloadJson.Contains(fixture.Email, StringComparison.OrdinalIgnoreCase)
                && message.LastError == null);
        });

        var manage = await admin.PostAsJsonAsync(
            "/api/v1/bookings/manage/view",
            new { token = fixture.ManageToken });
        manage.StatusCode.Should().Be(HttpStatusCode.NotFound);
        var review = await admin.PostAsJsonAsync(
            "/api/v1/reviews",
            new { token = fixture.ReviewToken, rating = 4, text = "Replay" });
        review.StatusCode.Should().Be(HttpStatusCode.BadRequest);

        using var anonymous = CreateClient();
        var login = await anonymous.PostAsJsonAsync("/api/v1/auth/login", new
        {
            email = fixture.Email,
            password = fixture.Password,
            turnstileToken = "verified-token",
        });
        login.StatusCode.Should().Be(HttpStatusCode.Unauthorized);
    }

    [Fact]
    public async Task Erase_ShouldRejectActiveBooking_WithoutChangingTravelerData()
    {
        var email = $"active-erasure-{Guid.NewGuid():n}@example.test";
        var bookingId = await SeedPendingBookingAsync(email);
        var beforeCount = await WithDbAsync(db => db.TravelerErasures.CountAsync());
        using var admin = await CreateAdminClientAsync();

        var response = await admin.PostAsJsonAsync(
            "/api/v1/admin/compliance/traveler-erasures",
            new { email });

        response.StatusCode.Should().Be(HttpStatusCode.Conflict);
        await WithDbAsync(async db =>
        {
            var booking = await db.Bookings.SingleAsync(row => row.Id == bookingId);
            booking.ContactEmail.Should().Be(email);
            booking.PersonalDataErasedAtUtc.Should().BeNull();
            (await db.TravelerErasures.CountAsync()).Should().Be(beforeCount);
        });
    }

    [Fact]
    public async Task Erase_ShouldRejectAdministratorAccount()
    {
        using var admin = await CreateAdminClientAsync();

        var response = await admin.PostAsJsonAsync(
            "/api/v1/admin/compliance/traveler-erasures",
            new { email = PostgresApiFactory.AdminEmail });

        response.StatusCode.Should().Be(HttpStatusCode.Conflict);
        await WithDbAsync(async db =>
        {
            var account = await db.Users.SingleAsync(
                user => user.NormalizedEmail == PostgresApiFactory.AdminEmail.ToUpperInvariant());
            account.Email.Should().Be(PostgresApiFactory.AdminEmail);
        });
    }

    [Fact]
    public async Task Erase_ShouldHandleCustomTripRequest_WithoutAccountOrBooking()
    {
        var email = $"lead-only-erasure-{Guid.NewGuid():n}@example.test";
        var requestId = await WithDbAsync(async db =>
        {
            var request = new CustomTripRequest
            {
                Name = "Lead Only Traveler",
                Email = email,
                Phone = "+995 555 000 000",
                Description = "A private custom itinerary.",
            };
            db.CustomTripRequests.Add(request);
            await db.SaveChangesAsync();
            return request.Id;
        });
        using var admin = await CreateAdminClientAsync();

        var response = await admin.PostAsJsonAsync(
            "/api/v1/admin/compliance/traveler-erasures",
            new { email });

        response.StatusCode.Should().Be(HttpStatusCode.OK);
        var result = await response.Content.ReadFromJsonAsync<ErasureResponse>();
        result.Should().NotBeNull();
        result!.BookingCount.Should().Be(0);
        result.CustomTripRequestCount.Should().Be(1);
        await WithDbAsync(async db =>
        {
            var request = await db.CustomTripRequests.SingleAsync(row => row.Id == requestId);
            request.Email.Should().Be($"erased-request-{requestId}@example.invalid");
            request.Description.Should().BeEmpty();
        });
    }

    [Fact]
    public async Task Erase_ShouldRequireAdministratorRole()
    {
        using var anonymous = CreateClient();
        (await anonymous.PostAsJsonAsync(
                "/api/v1/admin/compliance/traveler-erasures",
                new { email = "nobody@example.test" }))
            .StatusCode.Should().Be(HttpStatusCode.Unauthorized);

        var suffix = Guid.NewGuid().ToString("n");
        var email = $"erasure-driver-role-{suffix}@example.test";
        const string password = "Driver#Erasure1";
        using (var scope = factory.Services.CreateScope())
        {
            var userManager = scope.ServiceProvider.GetRequiredService<UserManager<AppUser>>();
            var user = new AppUser
            {
                UserName = email,
                Email = email,
                EmailConfirmed = true,
            };
            (await userManager.CreateAsync(user, password)).Succeeded.Should().BeTrue();
            (await userManager.AddToRoleAsync(user, RoleNames.Driver)).Succeeded.Should().BeTrue();
        }

        using var driver = CreateClient();
        var login = await driver.PostAsJsonAsync("/api/v1/auth/login", new
        {
            email,
            password,
            turnstileToken = "verified-token",
        });
        login.StatusCode.Should().Be(HttpStatusCode.OK);
        var token = (await login.Content.ReadFromJsonAsync<AuthResult>())!.AccessToken;
        driver.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);
        (await driver.PostAsJsonAsync(
                "/api/v1/admin/compliance/traveler-erasures",
                new { email = "nobody@example.test" }))
            .StatusCode.Should().Be(HttpStatusCode.Forbidden);
    }

    private async Task<ErasureFixture> SeedCompleteTravelerRecordAsync()
    {
        var suffix = Guid.NewGuid().ToString("n");
        var email = $"erase-{suffix}@example.test";
        const string password = "Traveler#Erase123";
        var marker = $"private-{suffix[..12]}";
        var catalog = await SeedCatalogAsync(suffix);
        var adminId = await WithDbAsync(db => PostgresApiFactoryAdminIdAsync(db));

        long userId;
        using (var scope = factory.Services.CreateScope())
        {
            var userManager = scope.ServiceProvider.GetRequiredService<UserManager<AppUser>>();
            var user = new AppUser
            {
                UserName = email,
                Email = email,
                EmailConfirmed = true,
                PhoneNumber = $"+995 {marker}",
            };
            (await userManager.CreateAsync(user, password)).Succeeded.Should().BeTrue();
            (await userManager.AddToRoleAsync(user, RoleNames.Traveler)).Succeeded.Should().BeTrue();
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            db.RefreshTokens.Add(new RefreshToken
            {
                UserId = user.Id,
                TokenHash = $"{Guid.NewGuid():n}{Guid.NewGuid():n}",
                FamilyId = Guid.NewGuid(),
                CreatedAtUtc = DateTime.UtcNow,
                ExpiresAtUtc = DateTime.UtcNow.AddDays(7),
            });
            await db.SaveChangesAsync();
            userId = user.Id;
        }

        var priceSnapshot = """{"route":"retained","totalTetri":50000}""";
        var booking = new BookingEntity
        {
            RouteProductId = catalog.RouteId,
            VehicleClassId = 1,
            PickupText = $"Pickup {marker}",
            DropoffText = $"Dropoff {marker}",
            FlightNumber = "ER123",
            Notes = $"Traveler note {marker}",
            AdminNotes = $"Admin note {marker}",
            Pax = 2,
            ContactName = $"Traveler {marker}",
            ContactEmail = email,
            ContactPhone = $"+995 {marker}",
            Status = BookingStatus.PendingConfirmation,
            Source = BookingSource.Web,
            PaymentMethod = PaymentMethod.Online,
            DispatchMode = DispatchMode.Direct,
            PriceSnapshotJson = priceSnapshot,
            TotalTetri = 50_000,
        };
        booking.SetPickup(DateOnly.FromDateTime(DateTime.UtcNow.AddDays(30)), new TimeOnly(10, 0));

        long bookingId;
        using (var scope = factory.Services.CreateScope())
        {
            var machine = scope.ServiceProvider.GetRequiredService<IBookingStateMachine>();
            bookingId = (await machine.CreateAsync(
                booking,
                BookingActor.Traveler,
                $"Created for {email}"))
                .Id;
        }

        var offerId = await WithDbAsync(async db =>
        {
            var offer = new BookingDispatchOffer
            {
                BookingId = bookingId,
                DriverId = catalog.DriverId,
                SentAtUtc = DateTime.UtcNow,
            };
            db.BookingDispatchOffers.Add(offer);
            await db.SaveChangesAsync();
            return offer.Id;
        });
        using (var scope = factory.Services.CreateScope())
        {
            var machine = scope.ServiceProvider.GetRequiredService<IBookingStateMachine>();
            (await machine.ConfirmOfferAsync(offerId)).Should().Be(OfferActionResult.Confirmed);
            (await machine.CompleteAsync(bookingId, BookingActor.ForAdmin(adminId))).Should().BeTrue();
        }

        var financial = await WithDbAsync(async db =>
        {
            var payment = new Payment
            {
                BookingId = bookingId,
                Provider = "fake",
                ProviderReference = $"payment-{suffix}",
                AmountTetri = 50_000,
            };
            payment.TryAdvanceTo(PaymentStatus.Captured, DateTime.UtcNow).Should().BeTrue();
            db.Payments.Add(payment);
            await db.SaveChangesAsync();

            var paymentEventPayload = JsonSerializer.Serialize(new { email, marker });
            var refund = new Refund
            {
                PaymentId = payment.Id,
                SourceKey = $"erasure-test-{suffix}",
                AmountTetri = 5_000,
                Reason = "partial adjustment",
                Status = RefundStatus.Succeeded,
                ProviderReference = $"refund-{suffix}",
            };
            var paymentEvent = new PaymentEvent
            {
                PaymentId = payment.Id,
                Provider = "fake",
                ProviderReference = payment.ProviderReference,
                RawPayloadJson = paymentEventPayload,
                ResolvedStatus = PaymentStatus.Captured,
                Note = PaymentEventNotes.Advanced,
            };
            var payout = new Payout
            {
                DriverId = catalog.DriverId,
                PeriodFrom = new DateOnly(2026, 7, 13),
                PeriodTo = new DateOnly(2026, 7, 19),
            };
            db.AddRange(refund, paymentEvent, payout);
            await db.SaveChangesAsync();

            var payoutItem = new PayoutItem
            {
                PayoutId = payout.Id,
                BookingId = bookingId,
                GrossTetri = 50_000,
                CommissionTetri = 10_000,
                NetTetri = 40_000,
            };
            var review = new Review
            {
                BookingId = bookingId,
                DriverId = catalog.DriverId,
                RouteProductId = catalog.RouteId,
                Rating = 5,
                Text = $"Review containing {marker} and {email}",
                Status = ReviewStatus.Approved,
                SubmittedAtUtc = DateTime.UtcNow,
                TokenUsedAtUtc = DateTime.UtcNow,
                ModeratedAtUtc = DateTime.UtcNow,
                ModeratedByUserId = adminId,
            };
            var customTrip = new CustomTripRequest
            {
                Name = $"Lead {marker}",
                Email = email,
                Phone = $"+995 {marker}",
                Description = $"Trip request containing {marker}",
                DateFrom = new DateOnly(2026, 10, 1),
                DateTo = new DateOnly(2026, 10, 2),
                Pax = 2,
                BudgetTetri = 90_000,
            };
            db.AddRange(payoutItem, review, customTrip);
            db.ConsentRecords.AddRange(
                BookingConsent(ConsentKind.Terms, bookingId, email),
                BookingConsent(ConsentKind.Privacy, bookingId, email));
            db.EmailLogs.AddRange(
                EmailAttempt(email, "booking-test", bookingId),
                EmailAttempt(email, "account-test", null));
            await db.SaveChangesAsync();

            db.AuditLog.AddRange(
                LegacyAudit(nameof(CustomTripRequest), customTrip.Id, adminId, email, marker),
                LegacyAudit(nameof(Review), review.Id, adminId, email, marker));
            var outbox = (await db.OutboxMessages.ToListAsync())
                .First(message => HasBookingId(message.PayloadJson, bookingId));
            outbox.LastError = $"Delivery to {email} failed";
            await db.SaveChangesAsync();

            return new
            {
                PaymentId = payment.Id,
                RefundId = refund.Id,
                PaymentEventId = paymentEvent.Id,
                PayoutId = payout.Id,
                PayoutItemId = payoutItem.Id,
                ReviewId = review.Id,
                CustomTripRequestId = customTrip.Id,
                PaymentEventPayload = paymentEventPayload,
                StoredPriceSnapshot = (await db.Bookings
                    .AsNoTracking()
                    .SingleAsync(row => row.Id == bookingId))
                    .PriceSnapshotJson,
            };
        });

        string manageToken;
        string reviewToken;
        using (var scope = factory.Services.CreateScope())
        {
            manageToken = scope.ServiceProvider.GetRequiredService<IBookingManageLinkService>()
                .IssueToken(bookingId, BookingManageTokenPurpose.View);
            reviewToken = scope.ServiceProvider.GetRequiredService<IReviewLinkService>()
                .IssueToken(bookingId);
        }

        return new ErasureFixture(
            email,
            password,
            marker,
            userId,
            bookingId,
            financial.PaymentId,
            financial.RefundId,
            financial.PaymentEventId,
            financial.PayoutId,
            financial.PayoutItemId,
            financial.ReviewId,
            financial.CustomTripRequestId,
            booking.PublicCode,
            financial.StoredPriceSnapshot,
            financial.PaymentEventPayload,
            manageToken,
            reviewToken);
    }

    private async Task<long> SeedPendingBookingAsync(string email)
    {
        var suffix = Guid.NewGuid().ToString("n");
        var catalog = await SeedCatalogAsync(suffix);
        var booking = new BookingEntity
        {
            RouteProductId = catalog.RouteId,
            VehicleClassId = 1,
            PickupText = "Pending pickup",
            Pax = 1,
            ContactName = "Active Traveler",
            ContactEmail = email,
            ContactPhone = "+995 000 000 000",
            Status = BookingStatus.PendingPayment,
            Source = BookingSource.Web,
            PaymentMethod = PaymentMethod.Online,
            DispatchMode = DispatchMode.Broadcast,
            PriceSnapshotJson = """{"totalTetri":25000}""",
            TotalTetri = 25_000,
        };
        booking.SetPickup(DateOnly.FromDateTime(DateTime.UtcNow.AddDays(40)), new TimeOnly(9, 0));
        using var scope = factory.Services.CreateScope();
        return (await scope.ServiceProvider.GetRequiredService<IBookingStateMachine>()
            .CreateAsync(booking, BookingActor.Traveler)).Id;
    }

    private async Task<(long RouteId, long DriverId)> SeedCatalogAsync(string suffix)
    {
        return await WithDbAsync(async db =>
        {
            var place = new Place
            {
                Slug = $"erasure-place-{suffix}",
                NameEn = "Erasure Test Place",
                Region = "Test",
                Lat = 41.7,
                Lng = 44.8,
            };
            db.Places.Add(place);
            await db.SaveChangesAsync();

            var route = new RouteProduct
            {
                Slug = $"erasure-route-{suffix}",
                TitleEn = "Erasure Test Route",
                SummaryEn = "Synthetic route for erasure tests.",
                Type = RouteType.DayTrip,
                DurationHours = 6,
                DeparturePlaceId = place.Id,
                Published = true,
            };
            var driver = new Driver
            {
                DisplayName = $"Erasure Driver {suffix[..8]}",
                Photo = "drivers/erasure-test.webp",
                Languages = ["en"],
                Status = DriverStatus.Active,
            };
            db.AddRange(route, driver);
            await db.SaveChangesAsync();
            db.Vehicles.Add(new Vehicle
            {
                DriverId = driver.Id,
                VehicleClassId = 1,
                Make = "Test",
                Model = "Sedan",
                Year = 2025,
                Plate = $"ER{driver.Id}",
                Seats = 3,
            });
            await db.SaveChangesAsync();
            return (route.Id, driver.Id);
        });
    }

    private async Task<HttpClient> CreateAdminClientAsync()
    {
        var client = CreateClient();
        var login = await client.PostAsJsonAsync("/api/v1/auth/login", new
        {
            email = PostgresApiFactory.AdminEmail,
            password = PostgresApiFactory.AdminPassword,
            turnstileToken = "verified-token",
        });
        login.StatusCode.Should().Be(HttpStatusCode.OK);
        var token = (await login.Content.ReadFromJsonAsync<AuthResult>())!.AccessToken;
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);
        return client;
    }

    private HttpClient CreateClient() => factory.CreateClient(new()
    {
        BaseAddress = new Uri("https://localhost"),
        HandleCookies = false,
    });

    private async Task WithDbAsync(Func<AppDbContext, Task> action)
    {
        using var scope = factory.Services.CreateScope();
        await action(scope.ServiceProvider.GetRequiredService<AppDbContext>());
    }

    private async Task<T> WithDbAsync<T>(Func<AppDbContext, Task<T>> action)
    {
        using var scope = factory.Services.CreateScope();
        return await action(scope.ServiceProvider.GetRequiredService<AppDbContext>());
    }

    private static Task<long> PostgresApiFactoryAdminIdAsync(AppDbContext db) => db.Users
        .Where(user => user.NormalizedEmail == PostgresApiFactory.AdminEmail.ToUpperInvariant())
        .Select(user => user.Id)
        .SingleAsync();

    private static ConsentRecord BookingConsent(ConsentKind kind, long bookingId, string email) => new()
    {
        Kind = kind,
        Context = ConsentContext.Booking,
        PolicyVersion = "test-v1",
        BookingId = bookingId,
        SubjectEmail = email.ToUpperInvariant(),
        AtUtc = DateTime.UtcNow,
    };

    private static EmailLog EmailAttempt(string email, string template, long? bookingId) => new()
    {
        To = email,
        Template = template,
        BookingId = bookingId,
        Status = EmailSendStatus.Sent,
        AtUtc = DateTime.UtcNow,
    };

    private static AuditLogEntry LegacyAudit(
        string entity,
        long entityId,
        long adminId,
        string email,
        string marker) => new()
        {
            AdminUserId = adminId,
            Action = AuditAction.Updated,
            Entity = entity,
            EntityId = entityId,
            DiffJson = JsonSerializer.Serialize(new { email, marker }),
            AtUtc = DateTime.UtcNow,
        };

    private static bool HasBookingId(string payloadJson, long bookingId)
    {
        using var payload = JsonDocument.Parse(payloadJson);
        return payload.RootElement.TryGetProperty("bookingId", out var value)
            && value.TryGetInt64(out var actual)
            && actual == bookingId;
    }
}
