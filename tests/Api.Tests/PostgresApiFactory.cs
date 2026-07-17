using System.Collections.Concurrent;
using Api.Infrastructure.Outbox;
using Api.Infrastructure.Turnstile;
using Api.Modules.Notifications;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Hosting;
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

    public void Reset() => _messages.Clear();

    public Task SendAsync(EmailMessage message, CancellationToken cancellationToken = default)
    {
        _messages.Enqueue(message);
        return Task.CompletedTask;
    }

    public EmailMessage LastTo(string email) => _messages.Last(m => m.To == email);
}

public sealed class StubTurnstileVerifier : ITurnstileVerifier
{
    public TurnstileVerificationResult Result { get; set; } = TurnstileVerificationResult.Verified;

    public int CallCount { get; private set; }

    public string? LastRemoteIp { get; private set; }

    /// <summary>The action the endpoint under test asked to verify against.</summary>
    public string? LastAction { get; private set; }

    public void Reset(TurnstileVerificationResult result = TurnstileVerificationResult.Verified)
    {
        Result = result;
        CallCount = 0;
        LastRemoteIp = null;
        LastAction = null;
    }

    public Task<TurnstileVerificationResult> VerifyAsync(
        string token,
        string expectedAction,
        string? remoteIp,
        CancellationToken cancellationToken = default)
    {
        CallCount++;
        LastRemoteIp = remoteIp;
        LastAction = expectedAction;
        return Task.FromResult(Result);
    }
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

    public StubTurnstileVerifier Turnstile { get; } = new();

    /// <summary>Direct database access for tests that exercise infrastructure below the HTTP surface.</summary>
    public string ConnectionString => _postgres.GetConnectionString();

    /// <summary>
    /// Whether the hosted outbox loop runs. Off by default so outbox row
    /// assertions stay deterministic; a subclass opts in to test the live loop.
    /// </summary>
    protected virtual bool RunOutboxProcessor => false;

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        base.ConfigureWebHost(builder);
        builder.UseSetting("ConnectionStrings:Default", _postgres.GetConnectionString());
        builder.UseSetting("MIGRATE_ON_START", "true");
        builder.UseSetting("Admin:Email", AdminEmail);
        builder.UseSetting("Admin:Password", AdminPassword);
        // Deep-link issuance needs a bot handle to build the URL; without one the
        // driver console's linking step is unavailable.
        builder.UseSetting("Telegram:BotUsername", "etiki_test_bot");
        builder.ConfigureTestServices(services =>
        {
            services.RemoveAll<IEmailSender>();
            services.AddSingleton<IEmailSender>(Emails);
            services.RemoveAll<ITurnstileVerifier>();
            services.AddSingleton<ITurnstileVerifier>(Turnstile);

            // The background outbox loop would race deterministic assertions on
            // outbox rows. Tests that exercise delivery drive the processor
            // directly; here the loop stays out of the way.
            if (!RunOutboxProcessor)
            {
                var hosted = services.Single(d => d.ImplementationType == typeof(OutboxProcessorService));
                services.Remove(hosted);
            }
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
