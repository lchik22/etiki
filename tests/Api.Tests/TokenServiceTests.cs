using Api.Domain;
using Api.Modules.Identity;
using FluentAssertions;
using Microsoft.Extensions.Options;
using Microsoft.IdentityModel.JsonWebTokens;
using Microsoft.IdentityModel.Tokens;

namespace Api.Tests;

public class TokenServiceTests
{
    private const string SigningKey = "token-service-test-key-0123456789abcdef";

    [Fact]
    public async Task CreateAccessToken_ShouldEmitExpectedClaims_AndShortExpiry()
    {
        var service = new TokenService(Options.Create(new JwtOptions
        {
            SigningKey = SigningKey,
            Issuer = "etiki-test",
        }));
        var user = new AppUser { Id = 42, Email = "claims@example.test" };

        var (token, expiresAtUtc) = service.CreateAccessToken(user, [RoleNames.Traveler, RoleNames.Admin]);

        var result = await new JsonWebTokenHandler().ValidateTokenAsync(token,
            new TokenValidationParameters
            {
                ValidIssuer = "etiki-test",
                ValidateAudience = false,
                IssuerSigningKey = new SymmetricSecurityKey(
                    System.Text.Encoding.UTF8.GetBytes(SigningKey)),
            });

        result.IsValid.Should().BeTrue();
        var jwt = (JsonWebToken)result.SecurityToken;
        jwt.Subject.Should().Be("42");
        jwt.GetClaim("email").Value.Should().Be("claims@example.test");
        jwt.Claims.Where(c => c.Type == TokenService.RoleClaimType).Select(c => c.Value)
            .Should().BeEquivalentTo(RoleNames.Traveler, RoleNames.Admin);
        expiresAtUtc.Should().BeCloseTo(
            DateTime.UtcNow.Add(TokenService.AccessTokenLifetime), TimeSpan.FromMinutes(1));
    }
}
