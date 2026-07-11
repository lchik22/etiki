using Api.Domain;
using Api.Infrastructure;
using Api.Modules.Notifications;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;

namespace Api.Tests;

[Collection(PostgresCollection.Name)]
public class EmailLogTests(PostgresApiFactory factory)
{
    [Fact]
    public async Task LoggingEmailSender_ShouldWriteEmailLogRow()
    {
        _ = factory.CreateClient(); // Ensures the host has started and migrated.
        using var scope = factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var sender = new LoggingEmailSender(db, NullLogger<LoggingEmailSender>.Instance);

        await sender.SendAsync(new EmailMessage(
            "log-test@example.test", "Subject", "<p>Body</p>", "email-verification"));

        var entry = await db.EmailLogs.SingleAsync(x => x.To == "log-test@example.test");
        entry.Template.Should().Be("email-verification");
        entry.Status.Should().Be(EmailSendStatus.Sent);
        entry.ProviderRef.Should().BeNull();
    }
}
