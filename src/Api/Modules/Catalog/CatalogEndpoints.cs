namespace Api.Modules.Catalog;

public static class CatalogEndpoints
{
    public static IEndpointRouteBuilder MapCatalogEndpoints(this IEndpointRouteBuilder app)
    {
        // Places, routes, vehicle classes, add-ons, and price-matrix endpoints are added with the catalog feature.
        return app;
    }
}
