namespace Api.Modules.Content;

public static class ContentEndpoints
{
    public static IEndpointRouteBuilder MapContentEndpoints(this IEndpointRouteBuilder app)
    {
        // Content pages, sitemap, and SEO metadata endpoints are added with the content feature.
        return app;
    }
}
