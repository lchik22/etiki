using Api.Modules.Reviews;
using FluentAssertions;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Options;

namespace Api.Tests;

public sealed class ReviewLinkServiceTests
{
    [Fact]
    public void Token_ShouldRoundTripOnlyBeforeItsExpiry()
    {
        var time = new MutableTimeProvider(new DateTimeOffset(2026, 7, 22, 8, 0, 0, TimeSpan.Zero));
        var service = CreateService(time);

        var token = service.IssueToken(42);

        service.TryReadToken(token, out var bookingId).Should().BeTrue();
        bookingId.Should().Be(42);

        time.UtcNow = time.UtcNow.AddDays(30);
        service.TryReadToken(token, out _).Should().BeFalse();
    }

    [Fact]
    public void Token_ShouldRejectTampering_AndAnotherPurpose()
    {
        var time = new MutableTimeProvider(DateTimeOffset.UtcNow);
        var provider = new EphemeralDataProtectionProvider();
        var service = CreateService(time, provider);
        var token = service.IssueToken(42);

        service.TryReadToken(token + "x", out _).Should().BeFalse();

        var otherPurposeToken = provider
            .CreateProtector("Etiki.ReviewSubmitLink", "v1", "another-operation")
            .Protect("42|9999999999");
        service.TryReadToken(otherPurposeToken, out _).Should().BeFalse();
    }

    [Fact]
    public void SubmitUrl_ShouldKeepCredentialInFragment_AndNormalizeLocale()
    {
        var service = CreateService(new MutableTimeProvider(DateTimeOffset.UtcNow));

        var url = service.IssueSubmitUrl(7, "ru");

        url.Should().StartWith("https://example.test/en/reviews/submit#token=");
        url.Should().NotContain("?token=");
    }

    private static ReviewLinkService CreateService(
        TimeProvider timeProvider,
        IDataProtectionProvider? provider = null)
    {
        var configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["App:PublicBaseUrl"] = "https://example.test",
            })
            .Build();
        return new ReviewLinkService(
            provider ?? new EphemeralDataProtectionProvider(),
            timeProvider,
            Options.Create(new ReviewOptions { TokenLifetimeDays = 30 }),
            configuration);
    }

    private sealed class MutableTimeProvider(DateTimeOffset utcNow) : TimeProvider
    {
        public DateTimeOffset UtcNow { get; set; } = utcNow;

        public override DateTimeOffset GetUtcNow() => UtcNow;
    }
}
