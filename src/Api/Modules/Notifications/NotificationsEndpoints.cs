using System.Security.Cryptography;
using System.Text;
using Api.Infrastructure;
using Api.Infrastructure.Auditing;
using Api.Modules.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace Api.Modules.Notifications;

public static class NotificationsEndpoints
{
    public static IEndpointRouteBuilder MapNotificationsEndpoints(this IEndpointRouteBuilder app)
    {
        app.MapPost("/api/v1/driver/telegram-link", IssueTelegramLink)
            .RequireAuthorization(AuthPolicies.Driver);

        app.MapGet("/api/v1/driver/telegram-link", GetTelegramLinkStatus)
            .RequireAuthorization(AuthPolicies.Driver);

        app.MapPost("/api/v1/telegram/webhook", HandleTelegramWebhook);

        return app;
    }

    private static async Task<IResult> IssueTelegramLink(
        HttpResponse response,
        ICurrentActor actor,
        ITelegramLinkService links,
        CancellationToken cancellationToken)
    {
        response.Headers.CacheControl = "no-store";
        if (actor.UserId is not { } userId)
        {
            return Results.Unauthorized();
        }

        try
        {
            var result = await links.IssueAsync(userId, cancellationToken);
            return result is null ? Results.NotFound() : Results.Ok(result);
        }
        catch (InvalidOperationException exception)
        {
            return Results.Problem(
                exception.Message,
                statusCode: StatusCodes.Status503ServiceUnavailable);
        }
    }

    private static async Task<IResult> GetTelegramLinkStatus(
        HttpResponse response,
        ICurrentActor actor,
        AppDbContext db,
        CancellationToken cancellationToken)
    {
        response.Headers.CacheControl = "no-store";
        if (actor.UserId is not { } userId)
        {
            return Results.Unauthorized();
        }

        var linked = await db.Drivers
            .AsNoTracking()
            .Where(driver => driver.UserId == userId)
            .Select(driver => (bool?)(driver.TelegramChatId != null))
            .SingleOrDefaultAsync(cancellationToken);
        return linked is null
            ? Results.NotFound()
            : Results.Ok(new TelegramLinkStatusResult(linked.Value));
    }

    private static async Task<IResult> HandleTelegramWebhook(
        HttpRequest request,
        IOptions<TelegramOptions> options,
        TelegramWebhookService webhook,
        CancellationToken cancellationToken)
    {
        var expectedSecret = options.Value.WebhookSecret;
        if (string.IsNullOrWhiteSpace(expectedSecret))
        {
            return Results.StatusCode(StatusCodes.Status503ServiceUnavailable);
        }

        var suppliedSecret = request.Headers["X-Telegram-Bot-Api-Secret-Token"].ToString();
        if (!SecretsMatch(expectedSecret, suppliedSecret))
        {
            return Results.Unauthorized();
        }

        var update = await request.ReadFromJsonAsync<TelegramUpdate>(cancellationToken);
        if (update is null)
        {
            return Results.BadRequest();
        }

        await webhook.HandleAsync(update, cancellationToken);
        return Results.Ok();
    }

    private static bool SecretsMatch(string expected, string supplied)
    {
        var expectedHash = SHA256.HashData(Encoding.UTF8.GetBytes(expected));
        var suppliedHash = SHA256.HashData(Encoding.UTF8.GetBytes(supplied));
        return CryptographicOperations.FixedTimeEquals(expectedHash, suppliedHash);
    }
}
