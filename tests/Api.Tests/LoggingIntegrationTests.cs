using System.Collections.Concurrent;
using FluentAssertions;
using Microsoft.AspNetCore.Hosting;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace Api.Tests;

public sealed record RecordedLog(
    string Category,
    LogLevel Level,
    string Message,
    Exception? Exception);

public sealed class RecordingLoggerProvider : ILoggerProvider
{
    private readonly ConcurrentQueue<RecordedLog> logs = new();

    public IReadOnlyCollection<RecordedLog> Logs => logs;

    public void Clear() => logs.Clear();

    public ILogger CreateLogger(string categoryName) => new RecordingLogger(categoryName, logs);

    public void Dispose()
    {
    }

    private sealed class RecordingLogger(
        string category,
        ConcurrentQueue<RecordedLog> logs) : ILogger
    {
        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => NoopScope.Instance;

        public bool IsEnabled(LogLevel logLevel) => logLevel >= LogLevel.Error;

        public void Log<TState>(
            LogLevel logLevel,
            EventId eventId,
            TState state,
            Exception? exception,
            Func<TState, Exception?, string> formatter)
        {
            if (IsEnabled(logLevel))
            {
                logs.Enqueue(new RecordedLog(category, logLevel, formatter(state, exception), exception));
            }
        }
    }

    private sealed class NoopScope : IDisposable
    {
        public static readonly NoopScope Instance = new();

        public void Dispose()
        {
        }
    }
}

public sealed class LoggingApiFactory : ApiFactory
{
    public RecordingLoggerProvider Logs { get; } = new();

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        base.ConfigureWebHost(builder);
        builder.ConfigureLogging(logging => logging.AddProvider(Logs));
    }
}

public sealed class LoggingIntegrationTests(LoggingApiFactory factory) : IClassFixture<LoggingApiFactory>
{
    [Fact]
    public void HandledError_ShouldReachRegisteredProvider_WhenSerilogOwnsLogging()
    {
        var logger = factory.Services.GetRequiredService<ILogger<LoggingIntegrationTests>>();
        factory.Logs.Clear();
        var exception = new InvalidOperationException("Handled delivery failure.");

        logger.LogError(exception, "Handled background operation {Operation} failed", "dispatch");

        var recorded = factory.Logs.Logs.Should().ContainSingle().Which;
        recorded.Category.Should().Be(typeof(LoggingIntegrationTests).FullName);
        recorded.Level.Should().Be(LogLevel.Error);
        recorded.Message.Should().ContainAll("Handled background operation", "dispatch", "failed");
        recorded.Exception.Should().BeSameAs(exception);
    }
}
