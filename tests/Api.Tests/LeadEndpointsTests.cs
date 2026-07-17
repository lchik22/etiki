using System.Net;
using System.Net.Http.Json;
using Api.Domain;
using Api.Infrastructure;
using Api.Infrastructure.Outbox;
using Api.Infrastructure.Turnstile;
using Api.Modules.Ops;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace Api.Tests;

/// <summary>
/// The public lead-capture forms, end to end: the record lands, the ops channel
/// is told, and an unverified submit writes nothing.
/// </summary>
public class LeadEndpointsTests(
    TelegramOutboxApiFactory factory) : IClassFixture<TelegramOutboxApiFactory>, IAsyncLifetime
{
    private const string CustomTripPath = "/api/v1/custom-trip-requests";
    private const string DriverApplicationPath = "/api/v1/driver-applications";

    public async Task InitializeAsync()
    {
        factory.Telegram.Reset();
        factory.Turnstile.Reset();
        await WithDbAsync(async db =>
        {
            await db.OutboxMessages.ExecuteDeleteAsync();
            await db.CustomTripRequests.ExecuteDeleteAsync();
            await db.DriverApplications.ExecuteDeleteAsync();
            return 0;
        });
    }

    public Task DisposeAsync() => Task.CompletedTask;

    [Fact]
    public async Task SubmitCustomTrip_ShouldRecordRequest_AndAlertOpsChannel()
    {
        using var client = factory.CreateClient();

        var response = await client.PostAsJsonAsync(CustomTripPath, CustomTripRequest());

        response.StatusCode.Should().Be(HttpStatusCode.Accepted);
        factory.Turnstile.CallCount.Should().Be(1);
        factory.Turnstile.LastAction.Should().Be(TurnstileActions.CustomTripSubmit);

        var record = await WithDbAsync(db => db.CustomTripRequests.SingleAsync());
        record.Name.Should().Be("Ada Traveler");
        record.Email.Should().Be("ada@example.test");
        record.Phone.Should().Be("+995500000001");
        record.Description.Should().Be("Five days across Svaneti, ending in Batumi.");
        record.DateFrom.Should().Be(FutureDate);
        record.DateTo.Should().Be(FutureDate.AddDays(4));
        record.Pax.Should().Be(3);
        record.BudgetTetri.Should().Be(150_000);
        record.Status.Should().Be(CustomTripRequestStatus.New);

        (await ProcessDueAsync()).Should().Be(1);

        var delivery = factory.Telegram.Deliveries.Should().ContainSingle().Subject;
        delivery.Message.ChatId.Should().Be(TelegramOutboxApiFactory.OpsChatId);
        delivery.Message.Text.Should().Contain("New custom trip request");
        delivery.Message.Text.Should().Contain("Ada Traveler");
        delivery.Message.Text.Should().Contain("ada@example.test");
        delivery.Message.Text.Should().Contain("+995500000001");
        delivery.Message.Text.Should().Contain("1500.00 GEL");
        delivery.Message.Text.Should().Contain("Five days across Svaneti");
    }

    [Fact]
    public async Task SubmitDriverApplication_ShouldRecordApplication_AndAlertOpsChannel()
    {
        using var client = factory.CreateClient();

        var response = await client.PostAsJsonAsync(DriverApplicationPath, DriverApplicationRequest());

        response.StatusCode.Should().Be(HttpStatusCode.Accepted);
        factory.Turnstile.CallCount.Should().Be(1);
        factory.Turnstile.LastAction.Should().Be(TurnstileActions.DriverApplicationSubmit);

        var record = await WithDbAsync(db => db.DriverApplications.SingleAsync());
        record.Name.Should().Be("Giorgi Driver");
        record.Email.Should().Be("giorgi@example.test");
        record.Phone.Should().Be("+995500000002");
        record.City.Should().Be("Tbilisi");
        record.VehicleDesc.Should().Be("2019 Toyota Land Cruiser, 6 seats.");
        record.Languages.Should().Be("Georgian, English");
        record.Status.Should().Be(DriverApplicationStatus.New);

        (await ProcessDueAsync()).Should().Be(1);

        var delivery = factory.Telegram.Deliveries.Should().ContainSingle().Subject;
        delivery.Message.ChatId.Should().Be(TelegramOutboxApiFactory.OpsChatId);
        delivery.Message.Text.Should().Contain("New driver application");
        delivery.Message.Text.Should().Contain("Giorgi Driver");
        delivery.Message.Text.Should().Contain("giorgi@example.test");
        delivery.Message.Text.Should().Contain("Tbilisi");
        delivery.Message.Text.Should().Contain("Land Cruiser");
    }

    /// <summary>
    /// A token minted on one form must not be spendable on another, so each
    /// endpoint has to verify against its own action.
    /// </summary>
    [Fact]
    public async Task Submit_ShouldVerifyEachFormAgainstItsOwnAction()
    {
        using var client = factory.CreateClient();

        await client.PostAsJsonAsync(CustomTripPath, CustomTripRequest());
        factory.Turnstile.LastAction.Should().Be(TurnstileActions.CustomTripSubmit);

        await client.PostAsJsonAsync(DriverApplicationPath, DriverApplicationRequest());
        factory.Turnstile.LastAction.Should().Be(TurnstileActions.DriverApplicationSubmit);

        factory.Turnstile.LastAction.Should().NotBe(TurnstileActions.BookingSubmit);
    }

    [Theory]
    [InlineData(TurnstileVerificationResult.Rejected, HttpStatusCode.BadRequest)]
    [InlineData(TurnstileVerificationResult.Unavailable, HttpStatusCode.ServiceUnavailable)]
    public async Task SubmitCustomTrip_ShouldFailClosed_WhenVerificationDoesNotSucceed(
        TurnstileVerificationResult verificationResult,
        HttpStatusCode expectedStatus)
    {
        factory.Turnstile.Reset(verificationResult);
        using var client = factory.CreateClient();

        var response = await client.PostAsJsonAsync(CustomTripPath, CustomTripRequest());

        response.StatusCode.Should().Be(expectedStatus);
        await AssertNothingRecordedAsync();
    }

    [Theory]
    [InlineData(TurnstileVerificationResult.Rejected, HttpStatusCode.BadRequest)]
    [InlineData(TurnstileVerificationResult.Unavailable, HttpStatusCode.ServiceUnavailable)]
    public async Task SubmitDriverApplication_ShouldFailClosed_WhenVerificationDoesNotSucceed(
        TurnstileVerificationResult verificationResult,
        HttpStatusCode expectedStatus)
    {
        factory.Turnstile.Reset(verificationResult);
        using var client = factory.CreateClient();

        var response = await client.PostAsJsonAsync(DriverApplicationPath, DriverApplicationRequest());

        response.StatusCode.Should().Be(expectedStatus);
        await AssertNothingRecordedAsync();
    }

    /// <summary>A scripted submit with no widget token never reaches verification.</summary>
    [Fact]
    public async Task Submit_ShouldRejectMissingVerificationToken_WithoutCallingTheProvider()
    {
        using var client = factory.CreateClient();

        var customTrip = await client.PostAsJsonAsync(
            CustomTripPath,
            CustomTripRequest() with { TurnstileToken = "" });
        var driverApplication = await client.PostAsJsonAsync(
            DriverApplicationPath,
            DriverApplicationRequest() with { TurnstileToken = "" });

        customTrip.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        driverApplication.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        factory.Turnstile.CallCount.Should().Be(0);
        await AssertNothingRecordedAsync();
    }

    [Fact]
    public async Task SubmitCustomTrip_ShouldRejectReversedDateRange()
    {
        using var client = factory.CreateClient();

        var response = await client.PostAsJsonAsync(
            CustomTripPath,
            CustomTripRequest() with { DateFrom = FutureDate.AddDays(4), DateTo = FutureDate });

        response.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        factory.Turnstile.CallCount.Should().Be(0);
        await AssertNothingRecordedAsync();
    }

    [Fact]
    public async Task SubmitCustomTrip_ShouldRejectDatesInThePast()
    {
        using var client = factory.CreateClient();

        var response = await client.PostAsJsonAsync(
            CustomTripPath,
            CustomTripRequest() with
            {
                DateFrom = FutureDate.AddYears(-1),
                DateTo = FutureDate.AddYears(-1).AddDays(4),
            });

        response.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        factory.Turnstile.CallCount.Should().Be(0);
        await AssertNothingRecordedAsync();
    }

    /// <summary>Dates, party size, and budget are optional: an idea alone is enough.</summary>
    [Fact]
    public async Task SubmitCustomTrip_ShouldAcceptRequestWithoutDatesPaxOrBudget()
    {
        using var client = factory.CreateClient();

        var response = await client.PostAsJsonAsync(
            CustomTripPath,
            CustomTripRequest() with
            {
                DateFrom = null,
                DateTo = null,
                Pax = null,
                BudgetTetri = null,
            });

        response.StatusCode.Should().Be(HttpStatusCode.Accepted);

        (await ProcessDueAsync()).Should().Be(1);

        var text = factory.Telegram.Deliveries.Should().ContainSingle().Subject.Message.Text;
        text.Should().Contain("Dates: not given");
        text.Should().Contain("Travelers: not given");
        text.Should().Contain("Budget: not given");
    }

    private async Task AssertNothingRecordedAsync() =>
        (await WithDbAsync(async db => (
            Requests: await db.CustomTripRequests.CountAsync(),
            Applications: await db.DriverApplications.CountAsync(),
            Outbox: await db.OutboxMessages.CountAsync())))
        .Should().Be((0, 0, 0));

    private static readonly DateOnly FutureDate =
        DateOnly.FromDateTime(DateTime.UtcNow.Date.AddDays(60));

    private static CustomTripRequestSubmission CustomTripRequest() => new(
        "Ada Traveler",
        "ada@example.test",
        "+995500000001",
        "Five days across Svaneti, ending in Batumi.",
        FutureDate,
        FutureDate.AddDays(4),
        3,
        150_000,
        "widget-token");

    private static DriverApplicationSubmission DriverApplicationRequest() => new(
        "Giorgi Driver",
        "giorgi@example.test",
        "+995500000002",
        "Tbilisi",
        "2019 Toyota Land Cruiser, 6 seats.",
        "Georgian, English",
        "widget-token");

    private async Task<T> WithDbAsync<T>(Func<AppDbContext, Task<T>> action)
    {
        using var scope = factory.Services.CreateScope();
        return await action(scope.ServiceProvider.GetRequiredService<AppDbContext>());
    }

    private async Task<int> ProcessDueAsync()
    {
        using var scope = factory.Services.CreateScope();
        return await scope.ServiceProvider.GetRequiredService<OutboxProcessor>()
            .ProcessDueAsync(CancellationToken.None);
    }
}
