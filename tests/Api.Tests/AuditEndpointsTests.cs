using System.Net;
using System.Net.Http.Json;
using Api.Domain;
using Api.Infrastructure;
using Api.Infrastructure.Auditing;
using FluentAssertions;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;

namespace Api.Tests;

[Collection(PostgresCollection.Name)]
public class AuditEndpointsTests(PostgresApiFactory factory)
{
    private record AuthResult(string AccessToken);

    private record EntryDto(
        long Id, long? AdminUserId, string? AdminEmail, string Action,
        string Entity, long EntityId, string DiffJson, DateTime AtUtc);

    private record ListDto(int Total, int Page, int PageSize, List<EntryDto> Items);

    [Fact]
    public async Task List_ShouldReject_WhenAnonymous()
    {
        using var client = CreateClient();
        var response = await client.GetAsync("/api/v1/admin/audit");
        response.StatusCode.Should().Be(HttpStatusCode.Unauthorized);
    }

    [Fact]
    public async Task List_ShouldFilterByEntityAndAction_AndPage()
    {
        var addOnId = await SeedAuditedAddOnAsync();

        using var client = CreateClient();
        var token = await LoginAsAdminAsync(client);

        var response = await GetAsync(client, token,
            $"/api/v1/admin/audit?entity={nameof(AddOn)}&entityId={addOnId}&action=updated&pageSize=10");
        response.StatusCode.Should().Be(HttpStatusCode.OK);

        var list = (await response.Content.ReadFromJsonAsync<ListDto>())!;
        list.Total.Should().Be(1);
        list.Items.Should().ContainSingle();
        list.Items[0].Action.Should().Be("Updated");
        list.Items[0].Entity.Should().Be(nameof(AddOn));
        list.Items[0].EntityId.Should().Be(addOnId);
        list.Items[0].DiffJson.Should().Contain("nameEn");
    }

    [Fact]
    public async Task List_ShouldRejectUnknownAction_WithProblem()
    {
        using var client = CreateClient();
        var token = await LoginAsAdminAsync(client);

        var response = await GetAsync(client, token, "/api/v1/admin/audit?action=frobnicated");
        response.StatusCode.Should().Be(HttpStatusCode.BadRequest);
    }

    private async Task<long> SeedAuditedAddOnAsync()
    {
        // Booting the host applies the migration chain before direct database access.
        _ = factory.Services;
        var options = new DbContextOptionsBuilder<AppDbContext>()
            .UseNpgsql(factory.ConnectionString)
            .AddInterceptors(new AuditSaveChangesInterceptor(new NullActor()))
            .Options;
        await using var db = new AppDbContext(options);

        var addOn = new AddOn
        {
            Code = $"audit-list-{Guid.NewGuid():n}",
            NameEn = "Booster seat",
            PriceTetri = 700,
            Active = true,
        };
        db.AddOns.Add(addOn);
        await db.SaveChangesAsync();
        addOn.NameEn = "Booster seat (updated)";
        addOn.UpdatedAtUtc = DateTime.UtcNow;
        await db.SaveChangesAsync();
        return addOn.Id;
    }

    private sealed class NullActor : ICurrentActor
    {
        public long? UserId => null;
    }

    private HttpClient CreateClient() => factory.CreateClient(new WebApplicationFactoryClientOptions
    {
        BaseAddress = new Uri("https://localhost"),
        HandleCookies = false,
    });

    private static async Task<string> LoginAsAdminAsync(HttpClient client)
    {
        var login = await client.PostAsJsonAsync("/api/v1/auth/login", new
        {
            email = PostgresApiFactory.AdminEmail,
            password = PostgresApiFactory.AdminPassword,
            turnstileToken = "verified-token",
        });
        login.StatusCode.Should().Be(HttpStatusCode.OK);
        return (await login.Content.ReadFromJsonAsync<AuthResult>())!.AccessToken;
    }

    private static Task<HttpResponseMessage> GetAsync(HttpClient client, string token, string path)
    {
        var request = new HttpRequestMessage(HttpMethod.Get, path);
        request.Headers.Authorization = new("Bearer", token);
        return client.SendAsync(request);
    }
}
