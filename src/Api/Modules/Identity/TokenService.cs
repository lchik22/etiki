using System.Security.Claims;
using System.Text;
using Api.Domain;
using Microsoft.Extensions.Options;
using Microsoft.IdentityModel.JsonWebTokens;
using Microsoft.IdentityModel.Tokens;

namespace Api.Modules.Identity;

/// <summary>
/// Issues short-lived access tokens. Access tokens are held in client memory only
/// (never persisted client-side), so their lifetime is deliberately short; session
/// continuity comes from the rotating refresh-token cookie.
/// </summary>
public sealed class TokenService(IOptions<JwtOptions> jwtOptions)
{
    public static readonly TimeSpan AccessTokenLifetime = TimeSpan.FromMinutes(15);

    public const string RoleClaimType = "role";

    private readonly JwtOptions _options = jwtOptions.Value;

    public (string AccessToken, DateTime ExpiresAtUtc) CreateAccessToken(
        AppUser user, IEnumerable<string> roles)
    {
        var expiresAtUtc = DateTime.UtcNow.Add(AccessTokenLifetime);

        var identity = new ClaimsIdentity();
        identity.AddClaim(new Claim(JwtRegisteredClaimNames.Sub, user.Id.ToString()));
        identity.AddClaim(new Claim(JwtRegisteredClaimNames.Jti, Guid.NewGuid().ToString()));
        if (user.Email is not null)
        {
            identity.AddClaim(new Claim(JwtRegisteredClaimNames.Email, user.Email));
        }
        foreach (var role in roles)
        {
            identity.AddClaim(new Claim(RoleClaimType, role));
        }

        var descriptor = new SecurityTokenDescriptor
        {
            Issuer = _options.Issuer,
            Subject = identity,
            Expires = expiresAtUtc,
            SigningCredentials = new SigningCredentials(
                new SymmetricSecurityKey(Encoding.UTF8.GetBytes(_options.SigningKey)),
                SecurityAlgorithms.HmacSha256),
        };

        var token = new JsonWebTokenHandler().CreateToken(descriptor);
        return (token, expiresAtUtc);
    }
}
