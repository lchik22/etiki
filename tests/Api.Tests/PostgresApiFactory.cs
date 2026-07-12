using System.Collections.Concurrent;
using Api.Modules.Notifications;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Testcontainers.PostgreSql;

namespace Api.Tests;

/// <summary>
/// Captures outbound email in memory so tests can follow verification links
/// without a provider.
/// </summary>
public sealed class RecordingEmailSender : IEmailSender
{
    private readonly ConcurrentQueue<EmailMessage> _messages = new();

    public IReadOnlyCollection<EmailMessage> Messages => _messages;

    public Task SendAsync(EmailMessage message, CancellationToken cancellationToken = default)
    {
        _messages.Enqueue(message);
        return Task.CompletedTask;
    }

    public EmailMessage LastTo(string email) => _messages.Last(m => m.To == email);
}

/// <summary>
/// Boots the API against a disposable Postgres container with the full migration
/// chain and startup seeding applied — the same path a fresh deployment takes.
/// Shared across test classes via a collection fixture; subclasses add further
/// backing containers by overriding the container lifecycle methods.
/// </summary>
public class PostgresApiFactory : ApiFactory, IAsyncLifetime
{
    public const string AdminEmail = "admin@example.test";
    public const string AdminPassword = "Adm1n#Integration1";

    // Same major as production (plain image, no extensions).
    private readonly PostgreSqlContainer _postgres = new PostgreSqlBuilder("postgres:16").Build();

    public RecordingEmailSender Emails { get; } = new();

    /// <summary>Direct database access for tests that exercise infrastructure below the HTTP surface.</summary>
    public string ConnectionString => _postgres.GetConnectionString();

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        base.ConfigureWebHost(builder);
        builder.UseSetting("ConnectionStrings:Default", _postgres.GetConnectionString());
        builder.UseSetting("MIGRATE_ON_START", "true");
        builder.UseSetting("Admin:Email", AdminEmail);
        builder.UseSetting("Admin:Password", AdminPassword);
        builder.ConfigureTestServices(services =>
        {
            services.RemoveAll<IEmailSender>();
            services.AddSingleton<IEmailSender>(Emails);
        });
    }

    Task IAsyncLifetime.InitializeAsync() => StartContainersAsync();

    async Task IAsyncLifetime.DisposeAsync()
    {
        await base.DisposeAsync();
        await DisposeContainersAsync();
    }

    protected virtual Task StartContainersAsync() => _postgres.StartAsync();

    protected virtual Task DisposeContainersAsync() => _postgres.DisposeAsync().AsTask();
}

[CollectionDefinition(Name)]
public sealed class PostgresCollection : ICollectionFixture<PostgresApiFactory>
{
    public const string Name = "postgres";
}
