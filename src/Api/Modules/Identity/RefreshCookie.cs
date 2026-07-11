namespace Api.Modules.Identity;

/// <summary>
/// The refresh token travels only in an httpOnly cookie scoped to the auth
/// endpoints, so scripts can never read it and it is not sent with ordinary API
/// requests.
/// </summary>
public static class RefreshCookie
{
    public const string Name = "etiki_refresh";

    /// <summary>Covers exactly the /refresh and /logout endpoints.</summary>
    public const string Path = "/api/v1/auth";

    public static void Set(HttpResponse response, string rawToken) =>
        response.Cookies.Append(Name, rawToken, new CookieOptions
        {
            HttpOnly = true,
            Secure = true,
            SameSite = SameSiteMode.Lax,
            Path = Path,
            MaxAge = RefreshTokenService.RefreshTokenLifetime,
        });

    public static void Delete(HttpResponse response) =>
        response.Cookies.Delete(Name, new CookieOptions
        {
            HttpOnly = true,
            Secure = true,
            SameSite = SameSiteMode.Lax,
            Path = Path,
        });
}
