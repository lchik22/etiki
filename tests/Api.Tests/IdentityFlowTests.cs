using System.Net;
using System.Net.Http.Json;
using System.Text.RegularExpressions;
using Api.Domain;
using Api.Infrastructure;
using Api.Infrastructure.Turnstile;
using Api.Modules.Identity;
using FluentAssertions;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace Api.Tests;

[Collection(PostgresCollection.Name)]
public class IdentityFlowTests(PostgresApiFactory factory)
{
    private record AuthUser(long Id, string Email, string[] Roles);

    private record AuthResult(string AccessToken, DateTime ExpiresAtUtc, AuthUser User);

    [Fact]
    public async Task AuthLifecycle_ShouldSupportRegisterVerifyLoginRefreshLogout()
    {
        using var client = CreateClient();
        const string email = "lifecycle@example.test";
        const string password = "Traveler#Pass1";

        // Register.
        var register = await client.PostAsJsonAsync(
            "/api/v1/auth/register",
            new
            {
                email,
                password,
                acceptedTermsAndPrivacy = true,
                turnstileToken = "verified-token",
            });
        register.StatusCode.Should().Be(HttpStatusCode.NoContent);

        await using (var scope = factory.Services.CreateAsyncScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            var records = await db.ConsentRecords
                .Where(record => record.SubjectUserId != null
                    && record.SubjectUser!.Email == email)
                .ToListAsync();
            records.Select(record => record.Kind)
                .Should().BeEquivalentTo([ConsentKind.Terms, ConsentKind.Privacy]);
            records.Should().OnlyContain(record =>
                record.Context == ConsentContext.Signup
                && record.PolicyVersion == "TODO(lasha)"
                && record.SubjectEmail == null
                && record.BookingId == null);
            records.Select(record => record.AtUtc).Distinct().Should().ContainSingle();
        }

        // Login is refused until the email is verified.
        var earlyLogin = await client.PostAsJsonAsync(
            "/api/v1/auth/login", new { email, password, turnstileToken = "verified-token" });
        earlyLogin.StatusCode.Should().Be(HttpStatusCode.Unauthorized);

        // Verify using the link from the captured email.
        var (userId, token) = ExtractVerification(factory.Emails.LastTo(email).HtmlBody);
        var verify = await client.PostAsJsonAsync(
            "/api/v1/auth/verify-email", new { userId, token });
        verify.StatusCode.Should().Be(HttpStatusCode.NoContent);

        // Login now succeeds with an access token and a refresh cookie.
        var login = await client.PostAsJsonAsync(
            "/api/v1/auth/login", new { email, password, turnstileToken = "verified-token" });
        login.StatusCode.Should().Be(HttpStatusCode.OK);
        var session = await login.Content.ReadFromJsonAsync<AuthResult>();
        session!.AccessToken.Should().NotBeNullOrEmpty();
        session.User.Email.Should().Be(email);
        session.User.Roles.Should().Equal("Traveler");
        var loginCookie = ExtractRefreshCookie(login);
        loginCookie.Should().NotBeNullOrEmpty();

        // The access token authenticates /me.
        using var meRequest = new HttpRequestMessage(HttpMethod.Get, "/api/v1/auth/me");
        meRequest.Headers.Authorization = new("Bearer", session.AccessToken);
        var me = await client.SendAsync(meRequest);
        me.StatusCode.Should().Be(HttpStatusCode.OK);
        (await me.Content.ReadFromJsonAsync<AuthUser>())!.Email.Should().Be(email);

        // Refresh rotates the cookie and returns a fresh access token.
        var refresh = await SendWithCookie(client, "/api/v1/auth/refresh", loginCookie!);
        refresh.StatusCode.Should().Be(HttpStatusCode.OK);
        var refreshedCookie = ExtractRefreshCookie(refresh);
        refreshedCookie.Should().NotBeNullOrEmpty().And.NotBe(loginCookie);
        (await refresh.Content.ReadFromJsonAsync<AuthResult>())!
            .AccessToken.Should().NotBeNullOrEmpty();

        // Logout revokes the session; the rotated token no longer refreshes.
        var logout = await SendWithCookie(client, "/api/v1/auth/logout", refreshedCookie!);
        logout.StatusCode.Should().Be(HttpStatusCode.NoContent);
        var afterLogout = await SendWithCookie(client, "/api/v1/auth/refresh", refreshedCookie!);
        afterLogout.StatusCode.Should().Be(HttpStatusCode.Unauthorized);
    }

    [Fact]
    public async Task Refresh_ShouldRevokeFamily_WhenTokenReused()
    {
        using var client = CreateClient();
        var firstCookie = await RegisterVerifyLogin(client, "reuse@example.test");

        // Legitimate rotation.
        var rotate = await SendWithCookie(client, "/api/v1/auth/refresh", firstCookie);
        rotate.StatusCode.Should().Be(HttpStatusCode.OK);
        var secondCookie = ExtractRefreshCookie(rotate)!;

        // Replaying the consumed token is rejected...
        var replay = await SendWithCookie(client, "/api/v1/auth/refresh", firstCookie);
        replay.StatusCode.Should().Be(HttpStatusCode.Unauthorized);

        // ...and revokes the whole family, killing the still-unused successor too.
        var successor = await SendWithCookie(client, "/api/v1/auth/refresh", secondCookie);
        successor.StatusCode.Should().Be(HttpStatusCode.Unauthorized);
    }

    [Fact]
    public async Task Login_ShouldReturnGenericUnauthorized_WhenPasswordWrong()
    {
        using var client = CreateClient();
        await RegisterVerifyLogin(client, "wrongpass@example.test");

        var login = await client.PostAsJsonAsync(
            "/api/v1/auth/login",
            new
            {
                email = "wrongpass@example.test",
                password = "Wrong#Pass1",
                turnstileToken = "verified-token",
            });
        login.StatusCode.Should().Be(HttpStatusCode.Unauthorized);
        (await login.Content.ReadAsStringAsync()).Should().Contain("Invalid email or password");
    }

    [Fact]
    public async Task Register_ShouldReject_WhenEmailAlreadyExists()
    {
        using var client = CreateClient();
        const string email = "duplicate@example.test";
        var first = await client.PostAsJsonAsync(
            "/api/v1/auth/register",
            new
            {
                email,
                password = "Traveler#Pass1",
                acceptedTermsAndPrivacy = true,
                turnstileToken = "verified-token",
            });
        first.StatusCode.Should().Be(HttpStatusCode.NoContent);

        var second = await client.PostAsJsonAsync(
            "/api/v1/auth/register",
            new
            {
                email,
                password = "Traveler#Pass1",
                acceptedTermsAndPrivacy = true,
                turnstileToken = "verified-token",
            });
        second.StatusCode.Should().Be(HttpStatusCode.BadRequest);
    }

    [Fact]
    public async Task Register_ShouldReject_WhenRequestInvalid()
    {
        using var client = CreateClient();
        var response = await client.PostAsJsonAsync(
            "/api/v1/auth/register",
            new
            {
                email = "not-an-email",
                password = "short",
                acceptedTermsAndPrivacy = true,
                turnstileToken = "verified-token",
            });
        response.StatusCode.Should().Be(HttpStatusCode.BadRequest);
    }

    [Fact]
    public async Task Register_ShouldRejectWithoutConsent_BeforeCreatingAccount()
    {
        using var client = CreateClient();
        var email = $"no-consent-{Guid.NewGuid():n}@example.test";

        var response = await client.PostAsJsonAsync(
            "/api/v1/auth/register",
            new
            {
                email,
                password = "Traveler#Pass1",
                acceptedTermsAndPrivacy = false,
                turnstileToken = "verified-token",
            });

        response.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        await using var scope = factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        (await db.Users.AnyAsync(user => user.Email == email)).Should().BeFalse();
    }

    [Fact]
    public async Task ResendVerification_ShouldReturnNoContent_WhenEmailUnknown()
    {
        using var client = CreateClient();
        var response = await client.PostAsJsonAsync(
            "/api/v1/auth/resend-verification",
            new { email = "nobody@example.test", turnstileToken = "verified-token" });
        response.StatusCode.Should().Be(HttpStatusCode.NoContent);
    }

    [Theory]
    [InlineData("/api/v1/auth/login", TurnstileActions.AuthLogin)]
    [InlineData("/api/v1/auth/register", TurnstileActions.AuthRegister)]
    [InlineData("/api/v1/auth/resend-verification", TurnstileActions.AuthResendVerification)]
    public async Task AnonymousAuthWrite_ShouldReject_WhenTurnstileRejects(
        string path,
        string expectedAction)
    {
        using var client = CreateClient();
        factory.Turnstile.Reset(TurnstileVerificationResult.Rejected);
        try
        {
            var response = await client.PostAsJsonAsync(path, new
            {
                email = $"challenge-{Guid.NewGuid():n}@example.test",
                password = "Traveler#Pass1",
                acceptedTermsAndPrivacy = true,
                turnstileToken = "rejected-token",
            });

            response.StatusCode.Should().Be(HttpStatusCode.BadRequest);
            factory.Turnstile.LastAction.Should().Be(expectedAction);
            factory.Turnstile.LastRemoteIp.Should().BeNull();
        }
        finally
        {
            factory.Turnstile.Reset();
        }
    }

    [Fact]
    public async Task Refresh_ShouldReturnUnauthorized_WhenCookieMissing()
    {
        using var client = CreateClient();
        var response = await client.PostAsync("/api/v1/auth/refresh", content: null);
        response.StatusCode.Should().Be(HttpStatusCode.Unauthorized);
    }

    private HttpClient CreateClient() => factory.CreateClient(new WebApplicationFactoryClientOptions
    {
        // https so the Secure refresh cookie is exercised; cookies are handled
        // manually because rotation tests need to replay old values.
        BaseAddress = new Uri("https://localhost"),
        HandleCookies = false,
    });

    /// <summary>Registers, verifies, and logs in a fresh user; returns the refresh cookie.</summary>
    private async Task<string> RegisterVerifyLogin(HttpClient client, string email)
    {
        const string password = "Traveler#Pass1";
        (await client.PostAsJsonAsync(
            "/api/v1/auth/register",
            new
            {
                email,
                password,
                acceptedTermsAndPrivacy = true,
                turnstileToken = "verified-token",
            }))
            .StatusCode.Should().Be(HttpStatusCode.NoContent);
        var (userId, token) = ExtractVerification(factory.Emails.LastTo(email).HtmlBody);
        (await client.PostAsJsonAsync("/api/v1/auth/verify-email", new { userId, token }))
            .StatusCode.Should().Be(HttpStatusCode.NoContent);
        var login = await client.PostAsJsonAsync("/api/v1/auth/login", new { email, password, turnstileToken = "verified-token" });
        login.StatusCode.Should().Be(HttpStatusCode.OK);
        return ExtractRefreshCookie(login)!;
    }

    private static (long UserId, string Token) ExtractVerification(string htmlBody)
    {
        var match = Regex.Match(htmlBody, @"uid=(\d+)(?:&|&amp;)token=([^""<\s]+)");
        match.Success.Should().BeTrue("the verification email must contain the uid/token link");
        return (long.Parse(match.Groups[1].Value), Uri.UnescapeDataString(match.Groups[2].Value));
    }

    private static string? ExtractRefreshCookie(HttpResponseMessage response)
    {
        if (!response.Headers.TryGetValues("Set-Cookie", out var values))
        {
            return null;
        }
        var cookie = values.FirstOrDefault(v => v.StartsWith($"{RefreshCookie.Name}="));
        var value = cookie?.Split(';')[0][$"{RefreshCookie.Name}=".Length..];
        return string.IsNullOrEmpty(value) ? null : value;
    }

    private static Task<HttpResponseMessage> SendWithCookie(
        HttpClient client, string path, string refreshToken)
    {
        var request = new HttpRequestMessage(HttpMethod.Post, path);
        request.Headers.Add("Cookie", $"{RefreshCookie.Name}={refreshToken}");
        return client.SendAsync(request);
    }
}
