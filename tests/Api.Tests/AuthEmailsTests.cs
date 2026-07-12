using Api.Modules.Identity;
using FluentAssertions;

namespace Api.Tests;

public class AuthEmailsTests
{
    [Fact]
    public void Verification_ShouldRenderHtmlAndTextBodies()
    {
        const string to = "traveler@example.test";
        const string link = "https://staging.etiki.ge/en/verify-email?uid=42&token=a%2Fb";

        var message = AuthEmails.Verification(to, link);

        message.To.Should().Be(to);
        message.Template.Should().Be(AuthEmails.VerificationTemplate);
        message.HtmlBody.Should().Contain("https://staging.etiki.ge/en/verify-email?uid=42&amp;token=a%2Fb");
        message.TextBody.Should().Contain(link);
    }
}
