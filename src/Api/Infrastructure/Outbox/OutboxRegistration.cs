namespace Api.Infrastructure.Outbox;

public static class OutboxRegistration
{
    public static IServiceCollection AddOutbox(this IServiceCollection services, IConfiguration configuration)
    {
        services.Configure<OutboxOptions>(configuration.GetSection(OutboxOptions.SectionName));
        services.AddSingleton<IOutboxNudge, OutboxNudge>();
        services.AddScoped<OutboxProcessor>();
        services.AddHostedService<OutboxProcessorService>();
        return services;
    }
}
