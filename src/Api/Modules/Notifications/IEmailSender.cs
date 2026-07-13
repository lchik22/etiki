namespace Api.Modules.Notifications;

/// <summary>
/// A fully rendered outbound email. <paramref name="Template"/> is the stable
/// identifier written to the email log — never the rendered content.
/// </summary>
public record EmailMessage(
    string To,
    string Subject,
    string HtmlBody,
    string Template,
    long? BookingId = null,
    string? TextBody = null,
    string? DeliveryKey = null);

/// <summary>
/// Sends transactional email. Every attempt is recorded in <c>EmailLog</c>.
/// Implementations may throw on provider failure; callers decide whether a send
/// failure fails their operation.
/// </summary>
public interface IEmailSender
{
    Task SendAsync(EmailMessage message, CancellationToken cancellationToken = default);
}
