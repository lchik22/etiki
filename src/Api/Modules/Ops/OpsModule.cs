namespace Api.Modules.Ops;

public static class OpsModule
{
    public static IServiceCollection AddOpsModule(this IServiceCollection services)
    {
        services.AddSingleton<ImageVariantService>();
        return services;
    }
}
