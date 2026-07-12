using Api.Modules.Catalog.Import;

namespace Api.Modules.Catalog;

public static class CatalogModule
{
    public static IServiceCollection AddCatalogModule(this IServiceCollection services)
    {
        services.AddScoped<CatalogImporter>();
        return services;
    }
}
