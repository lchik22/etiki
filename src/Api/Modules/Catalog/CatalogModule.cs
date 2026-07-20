using Api.Modules.Catalog.Import;

namespace Api.Modules.Catalog;

public static class CatalogModule
{
    public static IServiceCollection AddCatalogModule(
        this IServiceCollection services,
        IConfiguration configuration)
    {
        services.AddScoped<CatalogImporter>();
        services.AddOptions<NbgOptions>()
            .Bind(configuration.GetSection(NbgOptions.SectionName))
            .Validate(
                options => Uri.TryCreate(options.RatesUrl, UriKind.Absolute, out var uri) &&
                    (uri.Scheme == Uri.UriSchemeHttps || uri.Scheme == Uri.UriSchemeHttp),
                "Nbg:RatesUrl must be an absolute HTTP or HTTPS URL.")
            .ValidateOnStart();
        services.AddHttpClient<IFxRateImporter, NbgFxRateImporter>(client =>
            client.Timeout = TimeSpan.FromSeconds(15));
        return services;
    }
}
