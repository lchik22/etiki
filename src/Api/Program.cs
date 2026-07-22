using Api.Infrastructure;
using Api.Infrastructure.Auditing;
using Api.Infrastructure.Jobs;
using Api.Infrastructure.Outbox;
using Api.Infrastructure.RateLimiting;
using Api.Infrastructure.Storage;
using Api.Infrastructure.Turnstile;
using Api.Infrastructure.Uploads;
using Api.Modules.Booking;
using Api.Modules.Catalog;
using Api.Modules.Catalog.Import;
using Api.Modules.Compliance;
using Api.Modules.Content;
using Api.Modules.Identity;
using Api.Modules.Notifications;
using Api.Modules.Ops;
using Api.Modules.Payments;
using Api.Modules.Reviews;
using FluentValidation;
using Hangfire;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Diagnostics.HealthChecks;
using Microsoft.AspNetCore.HttpOverrides;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using Serilog;

// Bootstrap logger so failures before host configuration is read still produce output.
Log.Logger = new LoggerConfiguration()
    .WriteTo.Console()
    .CreateBootstrapLogger();

try
{
    // Command invocations reuse the host wiring for configuration and services;
    // their own arguments are not host configuration, so they are not passed on.
    var runningImport = ImportCommand.Matches(args);
    var builder = WebApplication.CreateBuilder(runningImport ? [] : args);

    // Serilog owns console output. Other providers registered by integrations
    // still receive the same events, including handled background exceptions.
    builder.Logging.ClearProviders();
    builder.Services.AddSerilog(
        (services, loggerConfiguration) => loggerConfiguration
            .ReadFrom.Configuration(builder.Configuration)
            .ReadFrom.Services(services)
            .Enrich.FromLogContext()
            .WriteTo.Console(),
        preserveStaticLogger: true,
        writeToProviders: true);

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

    // Behind Cloudflare + the reverse proxy, the TCP peer is the proxy, not the
    // caller. Cloudflare puts the real client IP in CF-Connecting-IP and the
    // proxy passes it through; it is honored only when the direct peer is inside
    // an explicitly trusted network (the proxy's), so the same header arriving
    // from anywhere else is ignored. Unset = no proxy (local dev, tests).
    var trustedNetworks = builder.Configuration["ForwardedHeaders:TrustedNetworks"];
    if (!string.IsNullOrWhiteSpace(trustedNetworks))
    {
        builder.Services.Configure<ForwardedHeadersOptions>(options =>
        {
            options.ForwardedHeaders =
                ForwardedHeaders.XForwardedFor | ForwardedHeaders.XForwardedProto;
            options.ForwardedForHeaderName = "CF-Connecting-IP";
            options.KnownIPNetworks.Clear();
            options.KnownProxies.Clear();
            foreach (var cidr in trustedNetworks.Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries))
            {
                options.KnownIPNetworks.Add(System.Net.IPNetwork.Parse(cidr));
            }
        });
    }

    builder.Services.AddProblemDetails();

    // Audited catalog and driver mutations are recorded by an interceptor on
    // every save; the actor comes from the authenticated request when present.
    builder.Services.AddScoped<ICurrentActor, HttpCurrentActor>();
    builder.Services.AddScoped<AuditSaveChangesInterceptor>();

    builder.Services.AddDbContext<AppDbContext>((serviceProvider, options) =>
        options
            .UseNpgsql(builder.Configuration.GetConnectionString("Default"))
            .AddInterceptors(serviceProvider.GetRequiredService<AuditSaveChangesInterceptor>()));

    // Keys live in the database so tokens minted before a container restart or
    // redeploy (email verification links, future signed artifacts) stay valid.
    builder.Services.AddDataProtection().PersistKeysToDbContext<AppDbContext>();

    builder.Services.AddHealthChecks()
        .AddDbContextCheck<AppDbContext>("database");

    builder.Services.AddValidatorsFromAssemblyContaining<Program>();
    builder.Services.AddAbuseRateLimiting(builder.Configuration);
    builder.Services.AddObjectStorage();
    builder.Services.AddTurnstile(builder.Configuration, builder.Environment);
    builder.Services.AddCatalogModule(builder.Configuration);
    builder.Services.AddBookingModule(builder.Configuration);
    builder.Services.AddOutbox(builder.Configuration);
    builder.Services.AddIdentityModule();
    builder.Services.AddNotificationsModule(builder.Configuration);
    builder.Services.AddReviewsModule(builder.Configuration);
    builder.Services.AddComplianceModule(builder.Configuration);
    builder.Services.AddContentModule();
    builder.Services.AddOpsModule();
    builder.Services.AddPaymentsModule(builder.Configuration);

    var jobsEnabled = !runningImport && builder.Configuration.GetValue("Jobs:Enabled", true);
    if (jobsEnabled)
    {
        builder.Services.AddRecurringJobs(builder.Configuration);
    }

    var app = builder.Build();

    if (runningImport)
    {
        return await ImportCommand.RunAsync(app.Services, args);
    }

    // Must run first so everything downstream (logging, rate-limit partitions)
    // sees the resolved client address, not the proxy's.
    app.UseForwardedHeaders();

    app.UseExceptionHandler();
    app.UseStatusCodePages();
    app.UseMiddleware<MultipartBodyLimitMiddleware>();
    app.UseRateLimiter();

    app.UseMiddleware<CorrelationIdMiddleware>();
    app.UseSerilogRequestLogging(options =>
    {
        // Request logs carry the resolved client IP so abuse and rate-limit
        // questions can be answered from logs alone. No other PII is logged.
        options.MessageTemplate =
            "HTTP {RequestMethod} {RequestPath} responded {StatusCode} in {Elapsed:0.0000} ms from {ClientIp}";
        options.EnrichDiagnosticContext = (diagnosticContext, httpContext) =>
            diagnosticContext.Set("ClientIp", httpContext.Connection.RemoteIpAddress);
    });

    app.UseAuthentication();
    app.UseAuthorization();

    if (jobsEnabled)
    {
        app.MapHangfireDashboardWithNoAuthorizationFilters("/hangfire")
            .RequireAuthorization(AuthPolicies.Admin);
    }

    // Liveness proves the process serves requests; readiness additionally requires
    // a reachable database, so orchestrators can distinguish "starting" from "up".
    app.MapHealthChecks("/health/live", new HealthCheckOptions { Predicate = _ => false });
    app.MapHealthChecks("/health/ready");

    app.MapIdentityEndpoints();
    app.MapCatalogEndpoints();
    app.MapAdminCatalogEndpoints();
    app.MapAdminDriverEndpoints();
    app.MapCatalogImportEndpoints();
    app.MapBookingEndpoints();
    app.MapAdminBookingEndpoints();
    app.MapDriverConsoleEndpoints();
    app.MapPaymentsEndpoints();
    app.MapAdminRefundEndpoints();
    app.MapAdminPayoutEndpoints();
    app.MapNotificationsEndpoints();
    app.MapContentEndpoints();
    app.MapAdminContentEndpoints();
    app.MapOpsEndpoints();
    app.MapLeadEndpoints();
    app.MapMediaEndpoints();
    app.MapAuditEndpoints();
    app.MapReviewEndpoints();
    app.MapComplianceEndpoints();

    // Deployment applies the full migration chain at startup when enabled
    // (dev/staging); environments that migrate out of band leave this off and
    // run the same seeding as part of their release process.
    if (app.Configuration.GetValue<bool>("MIGRATE_ON_START"))
    {
        using var scope = app.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        await db.Database.MigrateAsync();
        app.Logger.LogInformation("Database migrations applied");
        await IdentitySeeder.SeedAsync(scope.ServiceProvider);

        // Bucket provisioning is idempotent, like migrations. Skipped when object
        // storage is not configured so environments without MinIO still start.
        var s3Options = scope.ServiceProvider.GetRequiredService<IOptions<S3Options>>().Value;
        if (s3Options.IsConfigured)
        {
            await scope.ServiceProvider.GetRequiredService<IObjectStorage>().EnsureBucketsAsync();
            app.Logger.LogInformation("Object storage buckets provisioned");
        }
    }

    if (jobsEnabled)
    {
        app.Services.GetRequiredService<IRecurringJobManager>().RegisterRecurringJobs();
    }

    await app.RunAsync();
    return 0;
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
