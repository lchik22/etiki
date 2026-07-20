using System.Net;
using System.Net.Http.Json;
using Api.Domain;
using FluentAssertions;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.DependencyInjection;

namespace Api.Tests;

[Collection(PostgresCollection.Name)]
public class RoleEnforcementTests(PostgresApiFactory factory)
{
    private record AuthResult(string AccessToken);

    [Fact]
    public async Task OpsPing_ShouldReject_WhenAnonymous()
    {
        using var client = CreateClient();
        var response = await client.GetAsync("/api/v1/ops/ping");
        response.StatusCode.Should().Be(HttpStatusCode.Unauthorized);
    }

    [Fact]
    public async Task OpsPing_ShouldSucceed_WhenCallerIsAdmin()
    {
        using var client = CreateClient();
        var accessToken = await LoginAsync(
            client, PostgresApiFactory.AdminEmail, PostgresApiFactory.AdminPassword);

        var response = await SendAuthenticated(client, "/api/v1/ops/ping", accessToken);
        response.StatusCode.Should().Be(HttpStatusCode.NoContent);
    }

    [Fact]
    public async Task OpsPing_ShouldReject_WhenCallerIsDriver()
    {
        const string email = "driver-role@example.test";
        const string password = "Driver#Pass1";
        await CreateVerifiedUserInRole(email, password, RoleNames.Driver);

        using var client = CreateClient();
        var accessToken = await LoginAsync(client, email, password);

        var response = await SendAuthenticated(client, "/api/v1/ops/ping", accessToken);
        response.StatusCode.Should().Be(HttpStatusCode.Forbidden);
    }

    private HttpClient CreateClient() => factory.CreateClient(new WebApplicationFactoryClientOptions
    {
        BaseAddress = new Uri("https://localhost"),
        HandleCookies = false,
    });

    private async Task<string> LoginAsync(HttpClient client, string email, string password)
    {
        var login = await client.PostAsJsonAsync("/api/v1/auth/login", new { email, password, turnstileToken = "verified-token" });
        login.StatusCode.Should().Be(HttpStatusCode.OK);
        return (await login.Content.ReadFromJsonAsync<AuthResult>())!.AccessToken;
    }

    private static Task<HttpResponseMessage> SendAuthenticated(
        HttpClient client, string path, string accessToken)
    {
        var request = new HttpRequestMessage(HttpMethod.Get, path);
        request.Headers.Authorization = new("Bearer", accessToken);
        return client.SendAsync(request);
    }

    private async Task CreateVerifiedUserInRole(string email, string password, string role)
    {
        using var scope = factory.Services.CreateScope();
        var userManager = scope.ServiceProvider.GetRequiredService<UserManager<AppUser>>();
        var user = new AppUser { UserName = email, Email = email, EmailConfirmed = true };
        (await userManager.CreateAsync(user, password)).Succeeded.Should().BeTrue();
        (await userManager.AddToRoleAsync(user, role)).Succeeded.Should().BeTrue();
    }
}
