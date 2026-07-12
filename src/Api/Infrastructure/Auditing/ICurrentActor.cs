using Microsoft.IdentityModel.JsonWebTokens;

namespace Api.Infrastructure.Auditing;

/// <summary>The authenticated user on whose behalf the current unit of work runs.</summary>
public interface ICurrentActor
{
    /// <summary>User id, or null outside an authenticated request (startup seeding, CLI).</summary>
    long? UserId { get; }
}

/// <summary>Resolves the actor from the bearer token of the current HTTP request.</summary>
public sealed class HttpCurrentActor(IHttpContextAccessor httpContextAccessor) : ICurrentActor
{
    public long? UserId
    {
        get
        {
            var sub = httpContextAccessor.HttpContext?.User.FindFirst(JwtRegisteredClaimNames.Sub)?.Value;
            return long.TryParse(sub, out var id) ? id : null;
        }
    }
}
