using Api.Infrastructure.Outbox;
using Api.Modules.Booking;
using Api.Modules.Catalog;
using Api.Modules.Compliance;
using Api.Modules.Payments;
using Api.Modules.Reviews;
using Hangfire;
using Hangfire.Common;
using Hangfire.PostgreSql;

namespace Api.Infrastructure.Jobs;

public static class RecurringJobsRegistration
{
    public static IServiceCollection AddRecurringJobs(
        this IServiceCollection services,
        IConfiguration configuration)
    {
        var connectionString = configuration.GetConnectionString("Default");
        if (string.IsNullOrWhiteSpace(connectionString))
        {
            throw new InvalidOperationException(
                "ConnectionStrings:Default is required when recurring jobs are enabled.");
        }

        var workerCount = configuration.GetValue("Jobs:WorkerCount", 2);
        if (workerCount <= 0)
        {
            throw new InvalidOperationException("Jobs:WorkerCount must be greater than zero.");
        }

        services.AddHangfire(hangfire => hangfire
            .SetDataCompatibilityLevel(CompatibilityLevel.Version_180)
            .UseSimpleAssemblyNameTypeSerializer()
            .UseRecommendedSerializerSettings()
            .UsePostgreSqlStorage(
                bootstrapper => bootstrapper.UseNpgsqlConnection(connectionString),
                new PostgreSqlStorageOptions { PrepareSchemaIfNecessary = true }));
        services.AddHangfireServer(server => server.WorkerCount = workerCount);
        return services;
    }

    public static void RegisterRecurringJobs(this IRecurringJobManager manager)
    {
        var utc = new RecurringJobOptions { TimeZone = TimeZoneInfo.Utc };

        manager.AddOrUpdate(
            "booking-dispatch-reminders",
            Job.FromExpression<IBookingSweepService>(sweep =>
                sweep.SendDispatchRemindersAsync(CancellationToken.None)),
            Cron.Minutely(),
            utc);
        manager.AddOrUpdate(
            "booking-confirmation-escalations",
            Job.FromExpression<IBookingSweepService>(sweep =>
                sweep.EscalatePendingConfirmationsAsync(CancellationToken.None)),
            Cron.Minutely(),
            utc);
        manager.AddOrUpdate(
            "booking-confirmation-expiry",
            Job.FromExpression<IBookingSweepService>(sweep =>
                sweep.ExpirePendingConfirmationsAsync(CancellationToken.None)),
            Cron.Minutely(),
            utc);
        manager.AddOrUpdate(
            "booking-payment-abandon",
            Job.FromExpression<IBookingSweepService>(sweep =>
                sweep.AbandonPendingPaymentsAsync(CancellationToken.None)),
            Cron.Minutely(),
            utc);
        manager.AddOrUpdate(
            "booking-trip-reminders",
            Job.FromExpression<IBookingSweepService>(sweep =>
                sweep.SendTripRemindersAsync(CancellationToken.None)),
            "*/15 * * * *",
            utc);
        manager.AddOrUpdate(
            "booking-auto-complete",
            Job.FromExpression<IBookingSweepService>(sweep =>
                sweep.CompleteTripsAsync(CancellationToken.None)),
            Cron.Hourly(),
            utc);
        manager.AddOrUpdate(
            "review-invitations",
            Job.FromExpression<IReviewSweepService>(sweep =>
                sweep.SendInvitationsAsync(CancellationToken.None)),
            "*/15 * * * *",
            utc);
        manager.AddOrUpdate(
            "nbg-fx-rate-import",
            Job.FromExpression<IFxRateImporter>(importer =>
                importer.ImportLatestAsync(CancellationToken.None)),
            "15 20 * * *",
            utc);
        manager.AddOrUpdate(
            "payment-reconciliation",
            Job.FromExpression<IPaymentReconciliationService>(service =>
                service.ReconcileAsync(CancellationToken.None)),
            "0 21 * * *",
            utc);
        manager.AddOrUpdate(
            "weekly-payout-generation",
            Job.FromExpression<IPayoutGenerationService>(service =>
                service.GeneratePreviousWeekAsync(CancellationToken.None)),
            "30 20 * * 0",
            utc);
        manager.AddOrUpdate(
            "outbox-retention-purge",
            Job.FromExpression<IOutboxRetentionSweep>(sweep =>
                sweep.PurgeProcessedAsync(CancellationToken.None)),
            Cron.Daily(),
            utc);
        manager.AddOrUpdate(
            "kyc-document-retention",
            Job.FromExpression<IKycRetentionSweep>(sweep =>
                sweep.DeleteExpiredDocumentsAsync(CancellationToken.None)),
            "15 2 * * *",
            utc);
    }
}
