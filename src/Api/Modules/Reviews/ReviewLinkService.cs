using System.Globalization;
using System.Security.Cryptography;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.Extensions.Options;

namespace Api.Modules.Reviews;

public interface IReviewLinkService
{
    string IssueToken(long bookingId);

    bool TryReadToken(string token, out long bookingId);

    string IssueSubmitUrl(long bookingId, string locale);
}

/// <summary>
/// Issues opaque credentials for exactly one operation: submitting the review
/// belonging to a completed booking. Expiry is inside the protected payload so
/// validation remains deterministic under the application's clock.
/// </summary>
public sealed class ReviewLinkService : IReviewLinkService
{
    private const string RootPurpose = "Etiki.ReviewSubmitLink";
    private const string Version = "v1";
    private readonly IDataProtector _protector;
    private readonly TimeProvider _timeProvider;
    private readonly ReviewOptions _options;
    private readonly string _publicBaseUrl;

    public ReviewLinkService(
        IDataProtectionProvider dataProtectionProvider,
        TimeProvider timeProvider,
        IOptions<ReviewOptions> options,
        IConfiguration configuration)
    {
        _protector = dataProtectionProvider.CreateProtector(RootPurpose, Version, "submit");
        _timeProvider = timeProvider;
        _options = options.Value;
        _publicBaseUrl = (configuration["App:PublicBaseUrl"] ?? "http://localhost:4200")
            .TrimEnd('/');
    }

    public string IssueToken(long bookingId)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(bookingId);
        var expiresAt = _timeProvider.GetUtcNow().AddDays(_options.TokenLifetimeDays);
        return _protector.Protect(FormattableString.Invariant(
            $"{bookingId}|{expiresAt.ToUnixTimeSeconds()}"));
    }

    public bool TryReadToken(string token, out long bookingId)
    {
        bookingId = 0;
        if (string.IsNullOrWhiteSpace(token))
        {
            return false;
        }

        try
        {
            var values = _protector.Unprotect(token).Split('|');
            if (values.Length != 2
                || !long.TryParse(
                    values[0], NumberStyles.None, CultureInfo.InvariantCulture, out bookingId)
                || bookingId <= 0
                || !long.TryParse(
                    values[1], NumberStyles.None, CultureInfo.InvariantCulture, out var expiresUnix))
            {
                bookingId = 0;
                return false;
            }

            if (_timeProvider.GetUtcNow() >= DateTimeOffset.FromUnixTimeSeconds(expiresUnix))
            {
                bookingId = 0;
                return false;
            }

            return true;
        }
        catch (Exception exception) when (
            exception is CryptographicException or ArgumentOutOfRangeException)
        {
            bookingId = 0;
            return false;
        }
    }

    public string IssueSubmitUrl(long bookingId, string locale)
    {
        var supportedLocale = locale == "en" ? locale : "en";
        var token = IssueToken(bookingId);
        return $"{_publicBaseUrl}/{supportedLocale}/reviews/submit#token={Uri.EscapeDataString(token)}";
    }
}
