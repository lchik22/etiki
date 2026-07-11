using System.Security.Cryptography;
using Api.Domain;
using Api.Infrastructure;
using Microsoft.EntityFrameworkCore;

namespace Api.Modules.Identity;

public enum RefreshOutcome
{
    /// <summary>Token valid; a successor was issued in the same family.</summary>
    Rotated,

    /// <summary>Token unknown or expired.</summary>
    Invalid,

    /// <summary>Token was already rotated or revoked — treated as theft; the whole family is revoked.</summary>
    Reused,
}

public sealed record RefreshResult(RefreshOutcome Outcome, string? NewRawToken, AppUser? User);

/// <summary>
/// Issues, rotates, and revokes refresh tokens. Raw token values are returned to the
/// caller exactly once and only their SHA-256 hash is persisted.
/// </summary>
public sealed class RefreshTokenService(AppDbContext db, ILogger<RefreshTokenService> logger)
{
    public static readonly TimeSpan RefreshTokenLifetime = TimeSpan.FromDays(30);

    /// <summary>Starts a new token family (login).</summary>
    public async Task<string> IssueAsync(long userId, CancellationToken cancellationToken = default)
    {
        var raw = GenerateRawToken();
        db.RefreshTokens.Add(NewToken(userId, familyId: Guid.NewGuid(), raw));
        await db.SaveChangesAsync(cancellationToken);
        return raw;
    }

    /// <summary>
    /// Exchanges a presented token for a successor. A token that was already rotated
    /// or revoked indicates the value has been seen twice — either theft or a replay —
    /// so the entire family is revoked and the session ends.
    /// </summary>
    public async Task<RefreshResult> RotateAsync(string rawToken, CancellationToken cancellationToken = default)
    {
        var hash = Hash(rawToken);
        var token = await db.RefreshTokens
            .Include(x => x.User)
            .SingleOrDefaultAsync(x => x.TokenHash == hash, cancellationToken);

        if (token is null)
        {
            return new RefreshResult(RefreshOutcome.Invalid, null, null);
        }

        if (token.RevokedAtUtc is not null)
        {
            await RevokeFamilyAsync(token.FamilyId, cancellationToken);
            logger.LogWarning(
                "Refresh token reuse detected for user {UserId}; family revoked", token.UserId);
            return new RefreshResult(RefreshOutcome.Reused, null, null);
        }

        if (token.ExpiresAtUtc <= DateTime.UtcNow)
        {
            return new RefreshResult(RefreshOutcome.Invalid, null, null);
        }

        // Conditional update makes rotation single-winner: of two concurrent requests
        // presenting the same token, exactly one revokes it and issues the successor.
        var revoked = await db.RefreshTokens
            .Where(x => x.Id == token.Id && x.RevokedAtUtc == null)
            .ExecuteUpdateAsync(
                setters => setters.SetProperty(x => x.RevokedAtUtc, DateTime.UtcNow),
                cancellationToken);
        if (revoked == 0)
        {
            await RevokeFamilyAsync(token.FamilyId, cancellationToken);
            return new RefreshResult(RefreshOutcome.Reused, null, null);
        }

        var raw = GenerateRawToken();
        db.RefreshTokens.Add(NewToken(token.UserId, token.FamilyId, raw));
        await db.SaveChangesAsync(cancellationToken);
        return new RefreshResult(RefreshOutcome.Rotated, raw, token.User);
    }

    /// <summary>Revokes the family of the presented token (logout). Unknown tokens are a no-op.</summary>
    public async Task RevokeFamilyByRawTokenAsync(string rawToken, CancellationToken cancellationToken = default)
    {
        var hash = Hash(rawToken);
        var familyId = await db.RefreshTokens
            .Where(x => x.TokenHash == hash)
            .Select(x => (Guid?)x.FamilyId)
            .SingleOrDefaultAsync(cancellationToken);
        if (familyId is not null)
        {
            await RevokeFamilyAsync(familyId.Value, cancellationToken);
        }
    }

    private Task<int> RevokeFamilyAsync(Guid familyId, CancellationToken cancellationToken) =>
        db.RefreshTokens
            .Where(x => x.FamilyId == familyId && x.RevokedAtUtc == null)
            .ExecuteUpdateAsync(
                setters => setters.SetProperty(x => x.RevokedAtUtc, DateTime.UtcNow),
                cancellationToken);

    private static RefreshToken NewToken(long userId, Guid familyId, string raw) => new()
    {
        UserId = userId,
        FamilyId = familyId,
        TokenHash = Hash(raw),
        CreatedAtUtc = DateTime.UtcNow,
        ExpiresAtUtc = DateTime.UtcNow.Add(RefreshTokenLifetime),
    };

    internal static string GenerateRawToken() =>
        Base64UrlEncode(RandomNumberGenerator.GetBytes(32));

    internal static string Hash(string rawToken) =>
        Convert.ToHexStringLower(SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(rawToken)));

    private static string Base64UrlEncode(byte[] bytes) =>
        Convert.ToBase64String(bytes).TrimEnd('=').Replace('+', '-').Replace('/', '_');
}
