namespace Api.Modules.Content;

public static class ContentModule
{
    public static IServiceCollection AddContentModule(this IServiceCollection services)
    {
        // The rendering pipeline is built once and is safe to share.
        services.AddSingleton<MarkdownRenderer>();
        return services;
    }
}
