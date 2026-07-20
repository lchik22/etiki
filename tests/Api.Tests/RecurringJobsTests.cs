using System.Net;
using System.Net.Http.Json;
using FluentAssertions;
using Hangfire;
using Hangfire.Storage;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.DependencyInjection;

namespace Api.Tests;

public class RecurringJobsTests(HangfireApiFactory factory) : IClassFixture<HangfireApiFactory>
{
    private sealed record AuthResult(string AccessToken);

    [Fact]
    public void Startup_ShouldRegisterStableUtcSchedules()
    {
        var storage = factory.Services.GetRequiredService<JobStorage>();
        using var connection = storage.GetConnection();
        var jobs = connection.GetRecurringJobs().ToDictionary(job => job.Id);

        jobs["booking-dispatch-reminders"].Cron.Should().Be("* * * * *");
        jobs["booking-confirmation-escalations"].Cron.Should().Be("* * * * *");
        jobs["booking-confirmation-expiry"].Cron.Should().Be("* * * * *");
        jobs["booking-payment-abandon"].Cron.Should().Be("* * * * *");
        jobs["booking-trip-reminders"].Cron.Should().Be("*/15 * * * *");
        jobs["booking-auto-complete"].Cron.Should().Be("0 * * * *");
        jobs["nbg-fx-rate-import"].Cron.Should().Be("15 20 * * *");
        jobs["payment-reconciliation"].Cron.Should().Be("0 21 * * *");
        jobs["weekly-payout-generation"].Cron.Should().Be("30 20 * * 0");
        jobs["outbox-retention-purge"].Cron.Should().Be("0 0 * * *");
        jobs.Values.Should().OnlyContain(job => job.TimeZoneId == TimeZoneInfo.Utc.Id);
    }

    [Fact]
    public async Task Dashboard_ShouldRequireAdmin()
    {
        using var client = factory.CreateClient(new WebApplicationFactoryClientOptions
        {
            BaseAddress = new Uri("https://localhost"),
            HandleCookies = false,
        });

        (await client.GetAsync("/hangfire")).StatusCode.Should().Be(HttpStatusCode.Unauthorized);

        var login = await client.PostAsJsonAsync("/api/v1/auth/login", new
        {
            email = PostgresApiFactory.AdminEmail,
            password = PostgresApiFactory.AdminPassword,
        });
        var token = (await login.Content.ReadFromJsonAsync<AuthResult>())!.AccessToken;
        var request = new HttpRequestMessage(HttpMethod.Get, "/hangfire");
        request.Headers.Authorization = new("Bearer", token);

        (await client.SendAsync(request)).StatusCode.Should().Be(HttpStatusCode.OK);
    }
}
