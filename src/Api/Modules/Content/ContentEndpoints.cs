using System.Text;

namespace Api.Modules.Content;

public static class ContentEndpoints
{
    public static IEndpointRouteBuilder MapContentEndpoints(this IEndpointRouteBuilder app)
    {
        // Content pages and SEO metadata endpoints are added with the content feature.

        // Single-URL sitemap stub: proves the public-site proxy chain end to end.
        // Entries become database-generated once published catalog and content
        // records exist.
        app.MapGet("/api/v1/sitemap.xml", (IConfiguration config) =>
        {
            var baseUrl = (config["App:PublicBaseUrl"] ?? "http://localhost:4200").TrimEnd('/');
            var xml = $"""
                <?xml version="1.0" encoding="UTF-8"?>
                <urlset xmlns="http://www.sitemaps.org/schemas/sitemap/0.9">
                  <url><loc>{baseUrl}/en</loc></url>
                </urlset>
                """;
            return Results.Text(xml, "application/xml", Encoding.UTF8);
        });

        return app;
    }
}
