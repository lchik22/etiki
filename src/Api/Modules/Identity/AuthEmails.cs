using System.Net;
using Api.Modules.Notifications;

namespace Api.Modules.Identity;

/// <summary>Builds the identity-related transactional emails.</summary>
public static class AuthEmails
{
    public const string VerificationTemplate = "email-verification";

    public static EmailMessage Verification(string to, string verificationLink)
    {
        var link = WebUtility.HtmlEncode(verificationLink);
        var html = $"""
            <p>Welcome to ETIKI!</p>
            <p>Please confirm your email address by opening the link below:</p>
            <p><a href="{link}">{link}</a></p>
            <p>If you did not create an account, you can ignore this email.</p>
            """;
        return new EmailMessage(to, "Confirm your email address", html, VerificationTemplate);
    }
}
