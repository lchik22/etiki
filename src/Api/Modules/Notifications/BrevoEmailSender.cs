using System.Net.Http.Headers;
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
        if (!string.IsNullOrWhiteSpace(message.TextBody))
        {
            payload["textContent"] = message.TextBody;
        }

        request.Content = JsonContent.Create(payload);
        request.Content.Headers.ContentType = new MediaTypeHeaderValue("application/json");

        try
        {
            using var response = await httpClient.SendAsync(request, cancellationToken);
            response.EnsureSuccessStatusCode();
            var body = await response.Content.ReadFromJsonAsync<BrevoSendResponse>(cancellationToken);
            await WriteLogAsync(message, EmailSendStatus.Sent, body?.MessageId, cancellationToken);
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException)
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
            BookingId = message.BookingId,
            Status = status,
            ProviderRef = providerRef,
            AtUtc = DateTime.UtcNow,
        });
        await db.SaveChangesAsync(cancellationToken);
    }

    private sealed record BrevoSendResponse(string? MessageId);
}
