namespace Api.Modules.Ops;

public static class OpsModule
{
    public static IServiceCollection AddOpsModule(this IServiceCollection services)
    {
        services.AddSingleton<ImageVariantService>();
        services.AddScoped<ILeadSubmissionService, LeadSubmissionService>();
        return services;
    }
}
