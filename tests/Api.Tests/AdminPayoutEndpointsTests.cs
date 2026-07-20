using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using Api.Domain;
using Api.Infrastructure;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace Api.Tests;

[Collection(PostgresCollection.Name)]
public sealed class AdminPayoutEndpointsTests(PostgresApiFactory factory)
{
    private sealed record AuthResult(string AccessToken);

    private sealed record PayoutDto(
        long Id,
        int TotalTetri,
        string Status,
        string? BankReference,
        DateTime? PaidAtUtc);

    private sealed record PayoutListDto(int Total, List<PayoutDto> Items);

    [Fact]
    public async Task MarkPaid_ShouldBeAudited_Idempotent_AndOneWay()
    {
        var payoutId = await SeedPayoutAsync();
        using var client = CreateClient();
        await AuthorizeAsAdminAsync(client);

        var pending = await client.GetFromJsonAsync<PayoutListDto>(
            "/api/v1/admin/payouts?status=pending&page=1&pageSize=100");
        pending!.Items.Should().Contain(item => item.Id == payoutId && item.TotalTetri == 0);

        var response = await client.PostAsJsonAsync(
            $"/api/v1/admin/payouts/{payoutId}/mark-paid",
            new { bankReference = "  BANK-SETTLEMENT-42  " });

        response.StatusCode.Should().Be(HttpStatusCode.OK);
        var settled = (await response.Content.ReadFromJsonAsync<PayoutDto>())!;
        settled.Status.Should().Be("paid");
        settled.BankReference.Should().Be("BANK-SETTLEMENT-42");
        settled.PaidAtUtc.Should().NotBeNull();

        (await client.PostAsJsonAsync(
            $"/api/v1/admin/payouts/{payoutId}/mark-paid",
            new { bankReference = "BANK-SETTLEMENT-42" }))
            .StatusCode.Should().Be(HttpStatusCode.OK);
        (await client.PostAsJsonAsync(
            $"/api/v1/admin/payouts/{payoutId}/mark-paid",
            new { bankReference = "DIFFERENT-REFERENCE" }))
            .StatusCode.Should().Be(HttpStatusCode.Conflict);

        await using var scope = factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        (await db.AuditLog.CountAsync(entry => entry.Entity == nameof(Payout)
            && entry.EntityId == payoutId
            && entry.Action == AuditAction.Updated
            && entry.AdminUserId != null)).Should().Be(1);

        var payout = await db.Payouts.SingleAsync(item => item.Id == payoutId);
        payout.BankReference = "MUTATED";
        var act = () => db.SaveChangesAsync();
        await act.Should().ThrowAsync<DbUpdateException>();
    }

    [Fact]
    public async Task PayoutEndpoints_ShouldRequireAdmin_AndValidateReference()
    {
        using var anonymous = CreateClient();
        (await anonymous.GetAsync("/api/v1/admin/payouts"))
            .StatusCode.Should().Be(HttpStatusCode.Unauthorized);

        var payoutId = await SeedPayoutAsync();
        using var admin = CreateClient();
        await AuthorizeAsAdminAsync(admin);
        (await admin.PostAsJsonAsync(
            $"/api/v1/admin/payouts/{payoutId}/mark-paid",
            new { bankReference = "   " }))
            .StatusCode.Should().Be(HttpStatusCode.BadRequest);
    }

    private async Task<long> SeedPayoutAsync()
    {
        await using var scope = factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var suffix = Guid.NewGuid().ToString("n");
        var driver = new Driver
        {
            DisplayName = $"Payout Admin Driver {suffix}"[..35],
            Languages = ["ka"],
            Status = DriverStatus.Applied,
        };
        var periodFrom = DateOnly.FromDateTime(DateTime.UtcNow).AddDays(-14);
        while (periodFrom.DayOfWeek != DayOfWeek.Monday)
        {
            periodFrom = periodFrom.AddDays(-1);
        }
        var payout = new Payout
        {
            Driver = driver,
            PeriodFrom = periodFrom,
            PeriodTo = periodFrom.AddDays(6),
        };
        db.Payouts.Add(payout);
        await db.SaveChangesAsync();
        return payout.Id;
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
}
