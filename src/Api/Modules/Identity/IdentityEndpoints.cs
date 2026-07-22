using System.Security.Claims;
using Api.Domain;
using Api.Infrastructure;
using Api.Infrastructure.RateLimiting;
using Api.Infrastructure.Turnstile;
using Api.Modules.Compliance;
using Api.Modules.Notifications;
using Microsoft.AspNetCore.Identity;
using Microsoft.IdentityModel.JsonWebTokens;

namespace Api.Modules.Identity;

public record AuthUserResponse(long Id, string Email, string[] Roles);

public record AuthResponse(string AccessToken, DateTime ExpiresAtUtc, AuthUserResponse User);

public static class IdentityEndpoints
{
    public static IEndpointRouteBuilder MapIdentityEndpoints(this IEndpointRouteBuilder app)
    {
        var group = app.MapGroup("/api/v1/auth");

        group.MapPost("/register", Register)
            .WithValidation<RegisterRequest>()
            .RequireRateLimiting(RateLimitPolicies.Authentication);
        group.MapPost("/login", Login)
            .WithValidation<LoginRequest>()
            .RequireRateLimiting(RateLimitPolicies.Authentication);
        group.MapPost("/refresh", Refresh);
        group.MapPost("/logout", Logout);
        group.MapPost("/verify-email", VerifyEmail).WithValidation<VerifyEmailRequest>();
        group.MapPost("/resend-verification", ResendVerification)
            .WithValidation<ResendVerificationRequest>()
            .RequireRateLimiting(RateLimitPolicies.Authentication);
        group.MapGet("/me", Me).RequireAuthorization();

        return app;
    }

    private static async Task<IResult> Register(
        RegisterRequest request,
        UserManager<AppUser> userManager,
        AppDbContext db,
        IConsentRecorder consentRecorder,
        IEmailSender emailSender,
        IConfiguration configuration,
        ITurnstileVerifier turnstileVerifier,
        HttpContext httpContext,
        CancellationToken cancellationToken)
    {
        var verification = await VerifyTurnstileAsync(
            request.TurnstileToken,
            TurnstileActions.AuthRegister,
            turnstileVerifier,
            httpContext,
            cancellationToken);
        if (verification is not null)
        {
            return verification;
        }

        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);

        var user = new AppUser { UserName = request.Email, Email = request.Email };
        var created = await userManager.CreateAsync(user, request.Password);
        if (!created.Succeeded)
        {
            return IdentityProblem(created);
        }

        var roleAssigned = await userManager.AddToRoleAsync(user, RoleNames.Traveler);
        if (!roleAssigned.Succeeded)
        {
            throw new InvalidOperationException(
                $"Assigning the {RoleNames.Traveler} role failed — are roles seeded?");
        }

        consentRecorder.AddSignupConsent(user);
        await db.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);

        await SendVerificationEmailAsync(user, userManager, emailSender, configuration, cancellationToken);
        return TypedResults.NoContent();
    }

    private static async Task<IResult> Login(
        LoginRequest request,
        UserManager<AppUser> userManager,
        SignInManager<AppUser> signInManager,
        TokenService tokenService,
        RefreshTokenService refreshTokens,
        HttpContext httpContext,
        ITurnstileVerifier turnstileVerifier,
        CancellationToken cancellationToken)
    {
        var verification = await VerifyTurnstileAsync(
            request.TurnstileToken,
            TurnstileActions.AuthLogin,
            turnstileVerifier,
            httpContext,
            cancellationToken);
        if (verification is not null)
        {
            return verification;
        }

        var user = await userManager.FindByEmailAsync(request.Email);
        if (user is null)
        {
            return InvalidCredentials();
        }

        var check = await signInManager.CheckPasswordSignInAsync(
            user, request.Password, lockoutOnFailure: true);
        if (check.IsLockedOut)
        {
            return Unauthorized("Account is temporarily locked. Try again later.");
        }
        if (check.IsNotAllowed)
        {
            return Unauthorized("Email address is not verified.");
        }
        if (!check.Succeeded)
        {
            return InvalidCredentials();
        }

        return await IssueSessionAsync(user, userManager, tokenService, refreshTokens,
            httpContext, cancellationToken);
    }

    private static async Task<IResult> Refresh(
        UserManager<AppUser> userManager,
        TokenService tokenService,
        RefreshTokenService refreshTokens,
        HttpContext httpContext,
        CancellationToken cancellationToken)
    {
        var raw = httpContext.Request.Cookies[RefreshCookie.Name];
        if (string.IsNullOrEmpty(raw))
        {
            return Unauthorized("No refresh token.");
        }

        var result = await refreshTokens.RotateAsync(raw, cancellationToken);
        if (result.Outcome != RefreshOutcome.Rotated)
        {
            RefreshCookie.Delete(httpContext.Response);
            return Unauthorized("Refresh token is no longer valid.");
        }

        var user = result.User!;
        var roles = await userManager.GetRolesAsync(user);
        var (accessToken, expiresAtUtc) = tokenService.CreateAccessToken(user, roles);
        RefreshCookie.Set(httpContext.Response, result.NewRawToken!);
        return TypedResults.Ok(new AuthResponse(
            accessToken, expiresAtUtc, new AuthUserResponse(user.Id, user.Email!, [.. roles])));
    }

    private static async Task<IResult> Logout(
        RefreshTokenService refreshTokens,
        HttpContext httpContext,
        CancellationToken cancellationToken)
    {
        var raw = httpContext.Request.Cookies[RefreshCookie.Name];
        if (!string.IsNullOrEmpty(raw))
        {
            await refreshTokens.RevokeFamilyByRawTokenAsync(raw, cancellationToken);
        }

        RefreshCookie.Delete(httpContext.Response);
        return TypedResults.NoContent();
    }

    private static async Task<IResult> VerifyEmail(
        VerifyEmailRequest request,
        UserManager<AppUser> userManager)
    {
        var user = await userManager.FindByIdAsync(request.UserId.ToString());
        if (user is null)
        {
            return VerificationProblem();
        }
        if (user.EmailConfirmed)
        {
            // Re-opening an already-used link is not an error.
            return TypedResults.NoContent();
        }

        var result = await userManager.ConfirmEmailAsync(user, request.Token);
        return result.Succeeded ? TypedResults.NoContent() : VerificationProblem();
    }

    private static async Task<IResult> ResendVerification(
        ResendVerificationRequest request,
        UserManager<AppUser> userManager,
        IEmailSender emailSender,
        IConfiguration configuration,
        ITurnstileVerifier turnstileVerifier,
        HttpContext httpContext,
        CancellationToken cancellationToken)
    {
        var verification = await VerifyTurnstileAsync(
            request.TurnstileToken,
            TurnstileActions.AuthResendVerification,
            turnstileVerifier,
            httpContext,
            cancellationToken);
        if (verification is not null)
        {
            return verification;
        }

        // Always 204 so the endpoint cannot be used to probe which emails have accounts.
        var user = await userManager.FindByEmailAsync(request.Email);
        if (user is not null && !user.EmailConfirmed)
        {
            await SendVerificationEmailAsync(
                user, userManager, emailSender, configuration, cancellationToken);
        }

        return TypedResults.NoContent();
    }

    private static IResult Me(ClaimsPrincipal principal)
    {
        var id = long.Parse(principal.FindFirstValue(JwtRegisteredClaimNames.Sub)!);
        var email = principal.FindFirstValue(JwtRegisteredClaimNames.Email) ?? "";
        var roles = principal.FindAll(TokenService.RoleClaimType).Select(c => c.Value).ToArray();
        return TypedResults.Ok(new AuthUserResponse(id, email, roles));
    }

    private static async Task<IResult> IssueSessionAsync(
        AppUser user,
        UserManager<AppUser> userManager,
        TokenService tokenService,
        RefreshTokenService refreshTokens,
        HttpContext httpContext,
        CancellationToken cancellationToken)
    {
        var roles = await userManager.GetRolesAsync(user);
        var (accessToken, expiresAtUtc) = tokenService.CreateAccessToken(user, roles);
        var rawRefreshToken = await refreshTokens.IssueAsync(user.Id, cancellationToken);
        RefreshCookie.Set(httpContext.Response, rawRefreshToken);
        return TypedResults.Ok(new AuthResponse(
            accessToken, expiresAtUtc, new AuthUserResponse(user.Id, user.Email!, [.. roles])));
    }

    private static async Task SendVerificationEmailAsync(
        AppUser user,
        UserManager<AppUser> userManager,
        IEmailSender emailSender,
        IConfiguration configuration,
        CancellationToken cancellationToken)
    {
        var token = await userManager.GenerateEmailConfirmationTokenAsync(user);
        var baseUrl = (configuration["App:ConsoleBaseUrl"] ?? "http://localhost:4200").TrimEnd('/');
        var link = $"{baseUrl}/verify-email?uid={user.Id}&token={Uri.EscapeDataString(token)}";
        await emailSender.SendAsync(AuthEmails.Verification(user.Email!, link), cancellationToken);
    }

    private static IResult InvalidCredentials() => Unauthorized("Invalid email or password.");

    private static IResult Unauthorized(string title) =>
        TypedResults.Problem(title: title, statusCode: StatusCodes.Status401Unauthorized);

    private static IResult VerificationProblem() =>
        TypedResults.Problem(
            title: "Invalid or expired verification link.",
            statusCode: StatusCodes.Status400BadRequest);

    private static async Task<IResult?> VerifyTurnstileAsync(
        string token,
        string action,
        ITurnstileVerifier verifier,
        HttpContext httpContext,
        CancellationToken cancellationToken)
    {
        var result = await verifier.VerifyAsync(
            token,
            action,
            httpContext.Connection.RemoteIpAddress?.ToString(),
            cancellationToken);
        return result switch
        {
            TurnstileVerificationResult.Verified => null,
            TurnstileVerificationResult.Rejected => TypedResults.Problem(
                title: "Verification failed.",
                detail: "Complete the verification challenge again and resubmit.",
                statusCode: StatusCodes.Status400BadRequest),
            _ => TypedResults.Problem(
                title: "Verification is temporarily unavailable.",
                detail: "Nothing was submitted. Please try again shortly.",
                statusCode: StatusCodes.Status503ServiceUnavailable),
        };
    }

    private static IResult IdentityProblem(IdentityResult result) =>
        TypedResults.ValidationProblem(result.Errors
            .GroupBy(e => e.Code)
            .ToDictionary(g => g.Key, g => g.Select(e => e.Description).ToArray()));
}
