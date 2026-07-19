namespace Api.Infrastructure.Outbox;

public static class OutboxRegistration
{
    public static IServiceCollection AddOutbox(this IServiceCollection services, IConfiguration configuration)
    {
        services.AddOptions<OutboxOptions>()
            .Bind(configuration.GetSection(OutboxOptions.SectionName))
            .Validate(options => options.PollIntervalSeconds > 0,
                "Outbox:PollIntervalSeconds must be greater than zero.")
            .Validate(options => options.BatchSize > 0,
                "Outbox:BatchSize must be greater than zero.")
            .Validate(options => options.AlertAfterAttempts >= 0,
                "Outbox:AlertAfterAttempts cannot be negative.")
            .Validate(options => options.MaxAttempts > 0,
                "Outbox:MaxAttempts must be greater than zero.")
            .Validate(options => options.MaxAttempts >= options.AlertAfterAttempts,
                "Outbox:MaxAttempts must not be smaller than AlertAfterAttempts.")
            .Validate(options => options.RetryBaseDelaySeconds > 0,
                "Outbox:RetryBaseDelaySeconds must be greater than zero.")
            .Validate(options => options.RetryMaxDelaySeconds >= options.RetryBaseDelaySeconds,
                "Outbox:RetryMaxDelaySeconds must not be shorter than the base delay.")
            .Validate(options => options.RetentionDays > 0,
                "Outbox:RetentionDays must be greater than zero.")
            .ValidateOnStart();
        services.AddSingleton<IOutboxNudge, OutboxNudge>();
        services.AddScoped<OutboxProcessor>();
        services.AddScoped<IOutboxRetentionSweep, OutboxRetentionSweep>();
        services.AddHostedService<OutboxProcessorService>();
        return services;
    }
}
