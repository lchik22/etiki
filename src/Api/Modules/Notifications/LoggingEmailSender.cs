using Api.Domain;
using Api.Infrastructure;

namespace Api.Modules.Notifications;

/// <summary>
/// Development fallback used when no email provider is configured: writes the
/// message to the application log (so verification links can be followed from the
/// console) and records it in <c>EmailLog</c>. Never registered when a provider
/// API key is present.
/// </summary>
public sealed class LoggingEmailSender(AppDbContext db, ILogger<LoggingEmailSender> logger) : IEmailSender
{
    public async Task SendAsync(EmailMessage message, CancellationToken cancellationToken = default)
    {
        if (await EmailDeliveryLog.WasSentAsync(db, message.DeliveryKey, cancellationToken))
        {
            return;
        }

        logger.LogInformation(
            "No email provider configured; logging instead. To: {To}, Subject: {Subject}\n{Body}",
            message.To, message.Subject, message.HtmlBody);

        db.EmailLogs.Add(new EmailLog
        {
            To = message.To,
            Template = message.Template,
            DeliveryKey = message.DeliveryKey,
            BookingId = message.BookingId,
            Status = EmailSendStatus.Sent,
            ProviderRef = null,
            AtUtc = DateTime.UtcNow,
        });
        await db.SaveChangesAsync(cancellationToken);
    }
}
