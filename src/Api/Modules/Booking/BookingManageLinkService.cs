using System.Globalization;
using System.Security.Cryptography;
using Microsoft.AspNetCore.DataProtection;

namespace Api.Modules.Booking;

public enum BookingManageTokenPurpose
{
    View = 1,
    Cancel = 2,
}

/// <summary>
/// Issues opaque guest credentials bound to one booking and one operation.
/// The view credential may be shared in lifecycle email; cancellation uses a
/// distinct purpose so a token cannot be replayed against the wrong endpoint.
/// </summary>
public interface IBookingManageLinkService
{
    string IssueToken(long bookingId, BookingManageTokenPurpose purpose);

    bool TryReadToken(string token, BookingManageTokenPurpose purpose, out long bookingId);

    string IssueViewUrl(long bookingId, string locale);
}

public sealed class BookingManageLinkService : IBookingManageLinkService
{
    private const string RootPurpose = "Etiki.BookingManageLink";
    private const string Version = "v1";
    private readonly IDataProtector _viewProtector;
    private readonly IDataProtector _cancelProtector;
    private readonly string _publicBaseUrl;

    public BookingManageLinkService(
        IDataProtectionProvider dataProtectionProvider,
        IConfiguration configuration)
    {
        _viewProtector = dataProtectionProvider.CreateProtector(RootPurpose, Version, "view");
        _cancelProtector = dataProtectionProvider.CreateProtector(RootPurpose, Version, "cancel");
        _publicBaseUrl = (configuration["App:PublicBaseUrl"] ?? "http://localhost:4200")
            .TrimEnd('/');
    }

    public string IssueToken(long bookingId, BookingManageTokenPurpose purpose)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(bookingId);
        return ProtectorFor(purpose).Protect(
            bookingId.ToString(CultureInfo.InvariantCulture));
    }

    public bool TryReadToken(
        string token,
        BookingManageTokenPurpose purpose,
        out long bookingId)
    {
        bookingId = 0;
        if (string.IsNullOrWhiteSpace(token))
        {
            return false;
        }

        try
        {
            var value = ProtectorFor(purpose).Unprotect(token);
            return long.TryParse(
                value,
                NumberStyles.None,
                CultureInfo.InvariantCulture,
                out bookingId)
                && bookingId > 0;
        }
        catch (CryptographicException)
        {
            return false;
        }
    }

    public string IssueViewUrl(long bookingId, string locale)
    {
        var supportedLocale = locale == "en" ? locale : "en";
        var token = IssueToken(bookingId, BookingManageTokenPurpose.View);
        return $"{_publicBaseUrl}/{supportedLocale}/bookings/manage#token={Uri.EscapeDataString(token)}";
    }

    private IDataProtector ProtectorFor(BookingManageTokenPurpose purpose) => purpose switch
    {
        BookingManageTokenPurpose.View => _viewProtector,
        BookingManageTokenPurpose.Cancel => _cancelProtector,
        _ => throw new ArgumentOutOfRangeException(nameof(purpose), purpose, null),
    };
}
