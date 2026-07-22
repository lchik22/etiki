using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.RegularExpressions;
using Api.Domain;
using Api.Infrastructure;
using Api.Infrastructure.Outbox;
using Api.Modules.Booking;
using Api.Modules.Notifications;
using Api.Modules.Reviews;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using BookingEntity = Api.Domain.Booking;

namespace Api.Tests;

public sealed class ReviewApiFactory : PostgresApiFactory
{
}

public sealed class ReviewFlowTests(ReviewApiFactory factory) : IClassFixture<ReviewApiFactory>
{
    private sealed record AuthResult(string AccessToken);

    private sealed record AdminReviewDto(
        long Id,
        string BookingCode,
        string DriverName,
        string RouteTitle,
        int Rating,
        string Text,
        string Status,
        string? RejectionReason);

    private sealed record PublicReviewDto(int Rating, string Text, DateTime SubmittedAtUtc);

    private sealed record ReviewSummaryDto(int ReviewCount, decimal? AverageRating);

    private sealed record RouteDto(
        string Slug,
        ReviewSummaryDto ReviewSummary,
        List<PublicReviewDto> Reviews);

    private sealed record DriverDto(
        long Id,
        ReviewSummaryDto ReviewSummary,
        List<PublicReviewDto> Reviews);

    [Fact]
    public async Task Submit_ShouldConsumeTokenOnce_EvenWhenRequestsRace()
    {
        var catalog = await CreateCatalogAsync();
        var bookingId = await CreateCompletedBookingAsync(catalog);
        var token = IssueToken(bookingId);
        using var client = CreateClient();

        var attempts = await Task.WhenAll(
            client.PostAsJsonAsync("/api/v1/reviews", new
            {
                token,
                rating = 5,
                text = "A thoughtful and safe trip.",
            }),
            client.PostAsJsonAsync("/api/v1/reviews", new
            {
                token,
                rating = 4,
                text = "A duplicate racing submission.",
            }));

        attempts.Select(response => response.StatusCode)
            .Should().BeEquivalentTo([HttpStatusCode.Accepted, HttpStatusCode.Conflict]);

        await WithDbAsync(async db =>
        {
            var review = await db.Reviews.SingleAsync(row => row.BookingId == bookingId);
            review.Status.Should().Be(ReviewStatus.Pending);
            review.TokenUsedAtUtc.Should().NotBe(default);
            (await db.Reviews.CountAsync(row => row.BookingId == bookingId)).Should().Be(1);
        });
    }

    [Fact]
    public async Task Moderation_ShouldBeTerminal_AndPublishApprovedReviewsOnly()
    {
        var catalog = await CreateCatalogAsync();
        var approvedBooking = await CreateCompletedBookingAsync(catalog);
        var rejectedBooking = await CreateCompletedBookingAsync(catalog);
        var pendingBooking = await CreateCompletedBookingAsync(catalog);
        var approvedId = await SubmitAsync(approvedBooking, 5, "Warm, punctual, and careful.");
        var rejectedId = await SubmitAsync(rejectedBooking, 1, "This submission stays private.");
        var pendingId = await SubmitAsync(pendingBooking, 3, "Still waiting for moderation.");

        using var anonymous = CreateClient();
        (await anonymous.GetAsync("/api/v1/admin/reviews"))
            .StatusCode.Should().Be(HttpStatusCode.Unauthorized);

        using var admin = CreateClient();
        await AuthorizeAsAdminAsync(admin);
        var queue = await admin.GetFromJsonAsync<List<AdminReviewDto>>(
            "/api/v1/admin/reviews?status=pending");
        queue.Should().Contain(review => review.Id == approvedId);
        queue.Should().Contain(review => review.Id == rejectedId);
        queue.Should().Contain(review => review.Id == pendingId);

        (await admin.PostAsync($"/api/v1/admin/reviews/{approvedId}/approve", null))
            .StatusCode.Should().Be(HttpStatusCode.NoContent);
        (await admin.PostAsJsonAsync(
            $"/api/v1/admin/reviews/{rejectedId}/reject",
            new { reason = "   " }))
            .StatusCode.Should().Be(HttpStatusCode.BadRequest);
        (await admin.PostAsJsonAsync(
            $"/api/v1/admin/reviews/{rejectedId}/reject",
            new { reason = "  Contains claims that cannot be verified.  " }))
            .StatusCode.Should().Be(HttpStatusCode.NoContent);

        // Moderation is one-way; a terminal review never re-enters the queue.
        (await admin.PostAsJsonAsync(
            $"/api/v1/admin/reviews/{approvedId}/reject",
            new { reason = "Changed mind" }))
            .StatusCode.Should().Be(HttpStatusCode.Conflict);
        (await admin.PostAsync($"/api/v1/admin/reviews/{rejectedId}/approve", null))
            .StatusCode.Should().Be(HttpStatusCode.Conflict);

        var route = await anonymous.GetFromJsonAsync<RouteDto>(
            $"/api/v1/routes/{catalog.RouteSlug}");
        route!.ReviewSummary.Should().Be(new ReviewSummaryDto(1, 5m));
        route.Reviews.Should().ContainSingle()
            .Which.Text.Should().Be("Warm, punctual, and careful.");

        var driver = await anonymous.GetFromJsonAsync<DriverDto>(
            $"/api/v1/drivers/{catalog.DriverId}");
        driver!.ReviewSummary.Should().Be(new ReviewSummaryDto(1, 5m));
        driver.Reviews.Should().ContainSingle()
            .Which.Text.Should().Be("Warm, punctual, and careful.");

        await WithDbAsync(async db =>
        {
            var rejected = await db.Reviews.SingleAsync(row => row.Id == rejectedId);
            rejected.Status.Should().Be(ReviewStatus.Rejected);
            rejected.RejectionReason.Should().Be("Contains claims that cannot be verified.");
            rejected.ModeratedAtUtc.Should().NotBeNull();
            rejected.ModeratedByUserId.Should().NotBeNull();

            var auditedIds = await db.AuditLog
                .Where(entry => entry.Entity == nameof(Review)
                    && entry.Action == AuditAction.Updated
                    && entry.AdminUserId != null)
                .Select(entry => entry.EntityId)
                .ToListAsync();
            auditedIds.Should().Contain(approvedId).And.Contain(rejectedId);
        });
    }

    [Fact]
    public async Task InvitationSweep_ShouldQueueOnce_AndEmailASubmittableLink()
    {
        factory.Emails.Reset();
        var catalog = await CreateCatalogAsync();
        var bookingId = await CreateCompletedBookingAsync(catalog);
        await WithDbAsync(async db =>
        {
            var booking = await db.Bookings.SingleAsync(row => row.Id == bookingId);
            booking.StatusChangedAtUtc = DateTime.UtcNow.AddHours(-25);
            await db.SaveChangesAsync();
        });

        using (var scope = factory.Services.CreateScope())
        {
            var sweep = scope.ServiceProvider.GetRequiredService<IReviewSweepService>();
            (await sweep.SendInvitationsAsync()).Should().Be(1);
            (await sweep.SendInvitationsAsync()).Should().Be(0);
        }

        var message = await WithDbAsync(async db =>
        {
            var booking = await db.Bookings.SingleAsync(row => row.Id == bookingId);
            booking.ReviewEmailSentAtUtc.Should().NotBeNull();
            return await db.OutboxMessages.SingleAsync(row =>
                row.Type == OutboxMessageTypes.EmailReviewInvitation
                && EF.Functions.JsonContains(row.PayloadJson, $$"""{"bookingId":{{bookingId}}}"""));
        });
        using (var payload = JsonDocument.Parse(message.PayloadJson))
        {
            payload.RootElement.EnumerateObject().Select(property => property.Name)
                .Should().Equal("bookingId");
        }

        using (var scope = factory.Services.CreateScope())
        {
            var handler = scope.ServiceProvider.GetServices<IOutboxMessageHandler>()
                .Single(candidate => candidate.Type == OutboxMessageTypes.EmailReviewInvitation);
            await handler.HandleAsync(message, CancellationToken.None);
        }

        var email = factory.Emails.Messages.Should().ContainSingle().Which;
        email.To.Should().Contain("review-traveler-");
        email.Template.Should().Be(OutboxMessageTypes.EmailReviewInvitation);
        email.TextBody.Should().Contain("single-use link expires in 30 days");
        var match = Regex.Match(
            email.TextBody!,
            @"/reviews/submit#token=(\S+)",
            RegexOptions.CultureInvariant);
        match.Success.Should().BeTrue();
        var token = Uri.UnescapeDataString(match.Groups[1].Value);

        using var client = CreateClient();
        (await client.PostAsJsonAsync("/api/v1/reviews", new
        {
            token,
            rating = 5,
            text = "Submitted from the invitation email.",
        })).StatusCode.Should().Be(HttpStatusCode.Accepted);

        // A delayed retry after submission does not send another invitation.
        using (var scope = factory.Services.CreateScope())
        {
            var handler = scope.ServiceProvider.GetServices<IOutboxMessageHandler>()
                .Single(candidate => candidate.Type == OutboxMessageTypes.EmailReviewInvitation);
            await handler.HandleAsync(message, CancellationToken.None);
        }
        factory.Emails.Messages.Should().ContainSingle();
    }

    private async Task<long> SubmitAsync(long bookingId, int rating, string text)
    {
        using var client = CreateClient();
        var response = await client.PostAsJsonAsync("/api/v1/reviews", new
        {
            token = IssueToken(bookingId),
            rating,
            text,
        });
        response.StatusCode.Should().Be(HttpStatusCode.Accepted);
        return await WithDbAsync(db => db.Reviews
            .Where(row => row.BookingId == bookingId)
            .Select(row => row.Id)
            .SingleAsync());
    }

    private string IssueToken(long bookingId)
    {
        using var scope = factory.Services.CreateScope();
        return scope.ServiceProvider.GetRequiredService<IReviewLinkService>().IssueToken(bookingId);
    }

    private async Task<CatalogFixture> CreateCatalogAsync()
    {
        var suffix = Guid.NewGuid().ToString("n");
        return await WithDbAsync(async db =>
        {
            var place = new Place
            {
                Slug = $"review-place-{suffix}",
                NameEn = "Review Test Place",
                Region = "Test",
            };
            db.Places.Add(place);
            await db.SaveChangesAsync();
            var route = new RouteProduct
            {
                Slug = $"review-route-{suffix}",
                TitleEn = "Review Test Route",
                SummaryEn = "Synthetic route for review tests.",
                Type = RouteType.DayTrip,
                DurationHours = 6,
                DeparturePlaceId = place.Id,
                Published = true,
            };
            var driver = new Driver
            {
                DisplayName = $"Review Driver {suffix[..8]}",
                Photo = "drivers/review-test.webp",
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
                Plate = $"RV{driver.Id}",
                Seats = 3,
            });
            await db.SaveChangesAsync();
            return new CatalogFixture(route.Id, route.Slug, driver.Id);
        });
    }

    private async Task<long> CreateCompletedBookingAsync(CatalogFixture catalog)
    {
        var suffix = Guid.NewGuid().ToString("n");
        var booking = new BookingEntity
        {
            RouteProductId = catalog.RouteId,
            VehicleClassId = 1,
            PickupText = "Review pickup",
            Pax = 2,
            ContactName = "Review Traveler",
            ContactEmail = $"review-traveler-{suffix}@example.test",
            ContactPhone = "+995 000 000 000",
            Status = BookingStatus.PendingConfirmation,
            Source = BookingSource.Web,
            PaymentMethod = PaymentMethod.Offline,
            CollectedBy = CollectedBy.Driver,
            DispatchMode = DispatchMode.Direct,
            PriceSnapshotJson = """{"totalTetri":25000}""",
            TotalTetri = 25000,
        };
        booking.SetPickup(
            DateOnly.FromDateTime(DateTime.UtcNow.AddDays(30)),
            new TimeOnly(10, 0));

        long bookingId;
        using (var scope = factory.Services.CreateScope())
        {
            bookingId = (await scope.ServiceProvider.GetRequiredService<IBookingStateMachine>()
                .CreateAsync(booking, BookingActor.Traveler)).Id;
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
            (await machine.CompleteAsync(bookingId, BookingActor.ForAdmin(1))).Should().BeTrue();
        }

        return bookingId;
    }

    private async Task AuthorizeAsAdminAsync(HttpClient client)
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

    private sealed record CatalogFixture(long RouteId, string RouteSlug, long DriverId);
}
