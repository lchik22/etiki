namespace Api.Domain;

/// <summary>
/// One issued refresh token. Only a SHA-256 hash of the token is stored — the raw
/// value exists solely in the client's httpOnly cookie. Tokens issued at login start
/// a family (<see cref="FamilyId"/>); each rotation revokes the presented token and
/// issues a successor in the same family. Presenting an already-revoked token is
/// treated as theft and revokes the entire family.
/// </summary>
public class RefreshToken
{
    public long Id { get; set; }

    public long UserId { get; set; }

    public AppUser User { get; set; } = null!;

    /// <summary>Lowercase hex SHA-256 of the raw token value.</summary>
    public string TokenHash { get; set; } = null!;

    public Guid FamilyId { get; set; }

    public DateTime CreatedAtUtc { get; set; }

    public DateTime ExpiresAtUtc { get; set; }

    public DateTime? RevokedAtUtc { get; set; }
}
