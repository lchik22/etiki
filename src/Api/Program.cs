using Api.Infrastructure;
using Api.Modules.Booking;
using Api.Modules.Catalog;
using Api.Modules.Content;
using Api.Modules.Identity;
using Api.Modules.Notifications;
using Api.Modules.Ops;
using Api.Modules.Payments;
using Microsoft.AspNetCore.Diagnostics.HealthChecks;
using Microsoft.EntityFrameworkCore;
using Serilog;

// Bootstrap logger so failures before host configuration is read still produce output.
Log.Logger = new LoggerConfiguration()
    .WriteTo.Console()
    .CreateBootstrapLogger();

try
{
    var builder = WebApplication.CreateBuilder(args);

    // preserveStaticLogger keeps the bootstrap logger intact so multiple hosts
    // can start in one process (integration tests boot the app repeatedly).
    builder.Services.AddSerilog(
        (services, loggerConfiguration) => loggerConfiguration
            .ReadFrom.Configuration(builder.Configuration)
            .ReadFrom.Services(services)
            .Enrich.FromLogContext()
            .WriteTo.Console(),
        preserveStaticLogger: true);

    // Error monitoring is enabled only when a DSN is configured, so local
    // development works without an account. CI/CD sets SENTRY_RELEASE to the
    // git SHA so every event maps to an exact build.
    var sentryDsn = builder.Configuration["Sentry:Dsn"];
    if (!string.IsNullOrWhiteSpace(sentryDsn))
    {
        builder.WebHost.UseSentry(options =>
        {
            options.Dsn = sentryDsn;
            options.Release = builder.Configuration["SENTRY_RELEASE"];
            options.Environment = builder.Environment.EnvironmentName.ToLowerInvariant();
            options.TracesSampleRate = 0.0;
        });
    }

    builder.Services.AddProblemDetails();

    builder.Services.AddDbContext<AppDbContext>(options =>
        options.UseNpgsql(builder.Configuration.GetConnectionString("Default")));

    builder.Services.AddHealthChecks()
        .AddDbContextCheck<AppDbContext>("database");

    var app = builder.Build();

    app.UseExceptionHandler();
    app.UseStatusCodePages();

    app.UseMiddleware<CorrelationIdMiddleware>();
    app.UseSerilogRequestLogging();

    // Liveness proves the process serves requests; readiness additionally requires
    // a reachable database, so orchestrators can distinguish "starting" from "up".
    app.MapHealthChecks("/health/live", new HealthCheckOptions { Predicate = _ => false });
    app.MapHealthChecks("/health/ready");

    app.MapIdentityEndpoints();
    app.MapCatalogEndpoints();
    app.MapBookingEndpoints();
    app.MapPaymentsEndpoints();
    app.MapNotificationsEndpoints();
    app.MapContentEndpoints();
    app.MapOpsEndpoints();

    // Deployment applies the full migration chain at startup when enabled
    // (dev/staging); environments that migrate out of band leave this off.
    if (app.Configuration.GetValue<bool>("MIGRATE_ON_START"))
    {
        using var scope = app.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        await db.Database.MigrateAsync();
        app.Logger.LogInformation("Database migrations applied");
    }

    await app.RunAsync();
}
catch (Exception ex) when (ex is not HostAbortedException)
{
    Log.Fatal(ex, "Host terminated unexpectedly");
    throw;
}
finally
{
    await Log.CloseAndFlushAsync();
}

// Exposes the entry point to integration tests via WebApplicationFactory<Program>.
public partial class Program;
