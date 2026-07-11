namespace Api.Modules.Identity;

public sealed class JwtOptions
{
    public const string SectionName = "Jwt";

    /// <summary>HMAC-SHA256 needs at least a 256-bit key.</summary>
    public const int MinSigningKeyLength = 32;

    public string SigningKey { get; set; } = "";

    public string Issuer { get; set; } = "etiki";
}
