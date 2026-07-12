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
            <p><a href="{link}">Confirm your email address</a></p>
            <p>This step helps protect your account and makes sure booking updates are sent to the right inbox.</p>
            <p>If you did not create an account, you can ignore this email.</p>
            """;
        var text = $"""
            Welcome to ETIKI!

            Please confirm your email address by opening this link:
            {verificationLink}

            This step helps protect your account and makes sure booking updates are sent to the right inbox.

            If you did not create an account, you can ignore this email.
            """;
        return new EmailMessage(to, "Confirm your email address", html, VerificationTemplate, TextBody: text);
    }
}
