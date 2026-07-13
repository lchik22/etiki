using System.Net.Http.Headers;
using System.Text.Json;
using Api.Domain;
using Api.Infrastructure;

namespace Api.Modules.Notifications;

/// <summary>
/// Sends email through the Brevo transactional API. Registered only when an API
/// key is configured; otherwise <see cref="LoggingEmailSender"/> takes its place.
/// </summary>
public sealed class BrevoEmailSender(
    HttpClient httpClient,
    IConfiguration configuration,
    AppDbContext db,
    ILogger<BrevoEmailSender> logger) : IEmailSender
{
    public const string SendEndpoint = "https://api.brevo.com/v3/smtp/email";

    public async Task SendAsync(EmailMessage message, CancellationToken cancellationToken = default)
    {
        if (await EmailDeliveryLog.WasSentAsync(db, message.DeliveryKey, cancellationToken))
        {
            return;
        }

        var fromAddress = configuration["Email:FromAddress"]
            ?? throw new InvalidOperationException("Email:FromAddress must be configured when Brevo is enabled.");
        var fromName = configuration["Email:FromName"] ?? "ETIKI";

        using var request = new HttpRequestMessage(HttpMethod.Post, SendEndpoint);
        request.Headers.Add("api-key", configuration["Email:BrevoApiKey"]);
        var payload = new Dictionary<string, object?>
        {
            ["sender"] = new { email = fromAddress, name = fromName },
            ["to"] = new[] { new { email = message.To } },
            ["subject"] = message.Subject,
            ["htmlContent"] = message.HtmlBody,
        };
        if (message.DeliveryKey is not null)
        {
            payload["headers"] = new Dictionary<string, string>
            {
                ["idempotencyKey"] = message.DeliveryKey,
            };
        }
        if (!string.IsNullOrWhiteSpace(message.TextBody))
        {
            payload["textContent"] = message.TextBody;
        }

        request.Content = JsonContent.Create(payload);
        request.Content.Headers.ContentType = new MediaTypeHeaderValue("application/json");

        try
        {
            using var response = await httpClient.SendAsync(request, cancellationToken);
            var responseBody = await response.Content.ReadAsStringAsync(cancellationToken);
            if (message.DeliveryKey is not null
                && ReadErrorCode(responseBody) == "duplicate_parameter")
            {
                // Brevo returns this when the same keyed request was already
                // accepted inside its idempotency window. No second email is sent.
                await WriteLogAsync(message, EmailSendStatus.Sent, providerRef: null, cancellationToken);
                return;
            }

            response.EnsureSuccessStatusCode();
            var body = DeserializeResponse(responseBody);
            await WriteLogAsync(message, EmailSendStatus.Sent, body?.MessageId, cancellationToken);
        }
        catch (Exception ex) when (
            ex is HttpRequestException
            || ex is TaskCanceledException && !cancellationToken.IsCancellationRequested)
        {
            logger.LogError(ex, "Email send failed for template {Template}", message.Template);
            await WriteLogAsync(message, EmailSendStatus.Failed, providerRef: null, cancellationToken);
            throw;
        }
    }

    private async Task WriteLogAsync(
        EmailMessage message, EmailSendStatus status, string? providerRef, CancellationToken cancellationToken)
    {
        db.EmailLogs.Add(new EmailLog
        {
            To = message.To,
            Template = message.Template,
            DeliveryKey = message.DeliveryKey,
            BookingId = message.BookingId,
            Status = status,
            ProviderRef = providerRef,
            AtUtc = DateTime.UtcNow,
        });
        await db.SaveChangesAsync(cancellationToken);
    }

    private static BrevoSendResponse? DeserializeResponse(string responseBody)
    {
        try
        {
            return JsonSerializer.Deserialize<BrevoSendResponse>(responseBody, JsonSerializerOptions.Web);
        }
        catch (JsonException)
        {
            // A successful provider status is authoritative even if it omitted
            // or changed the optional message-id response shape.
            return null;
        }
    }

    private static string? ReadErrorCode(string responseBody)
    {
        try
        {
            using var body = JsonDocument.Parse(responseBody);
            return body.RootElement.TryGetProperty("code", out var code)
                ? code.GetString()
                : null;
        }
        catch (JsonException)
        {
            return null;
        }
    }

    private sealed record BrevoSendResponse(string? MessageId);
}
