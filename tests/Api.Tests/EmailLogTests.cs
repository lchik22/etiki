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

    [Fact]
    public async Task LoggingEmailSender_ShouldSkipRedelivery_WhenDeliveryKeyAlreadySucceeded()
    {
        _ = factory.CreateClient();
        using var scope = factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var sender = new LoggingEmailSender(db, NullLogger<LoggingEmailSender>.Instance);
        var key = Guid.NewGuid().ToString();
        var message = new EmailMessage(
            $"keyed-{key}@example.test",
            "Subject",
            "<p>Body</p>",
            "booking-test",
            DeliveryKey: key);

        await sender.SendAsync(message);
        await sender.SendAsync(message);

        (await db.EmailLogs.CountAsync(entry => entry.DeliveryKey == key))
            .Should().Be(1);
    }

    [Fact]
    public async Task EmailLog_ShouldAllowFailedRetries_ButOnlyOneSuccessfulDeliveryKey()
    {
        _ = factory.CreateClient();
        var key = Guid.NewGuid().ToString();
        using (var scope = factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            db.EmailLogs.AddRange(
                Entry(key, EmailSendStatus.Failed),
                Entry(key, EmailSendStatus.Failed),
                Entry(key, EmailSendStatus.Sent));
            await db.SaveChangesAsync();
        }

        using (var scope = factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            db.EmailLogs.Add(Entry(key, EmailSendStatus.Sent));
            var action = () => db.SaveChangesAsync();
            await action.Should().ThrowAsync<DbUpdateException>();
        }

        static EmailLog Entry(string deliveryKey, EmailSendStatus status) => new()
        {
            To = "delivery-key@example.test",
            Template = "booking-test",
            DeliveryKey = deliveryKey,
            Status = status,
            AtUtc = DateTime.UtcNow,
        };
    }
}
