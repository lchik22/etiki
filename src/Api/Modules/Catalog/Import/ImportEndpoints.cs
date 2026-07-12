using Api.Modules.Identity;

namespace Api.Modules.Catalog.Import;

public static class ImportEndpoints
{
    public static IEndpointRouteBuilder MapCatalogImportEndpoints(this IEndpointRouteBuilder app)
    {
        // Bearer-token authenticated multipart upload; no cookie carries authority,
        // so the form antiforgery token would protect nothing.
        app.MapGroup("/api/v1/admin/catalog")
            .RequireAuthorization(AuthPolicies.Admin)
            .MapPost("/import", Import)
            .DisableAntiforgery();

        return app;
    }

    private static async Task<IResult> Import(
        HttpRequest request,
        CatalogImporter importer,
        CancellationToken cancellationToken,
        bool dryRun = false)
    {
        if (!request.HasFormContentType)
        {
            return TypedResults.Problem(
                title: "Multipart form data expected.",
                detail: "Attach the seed CSV files as form files named places, drive_times, "
                    + "routes, route_stops, price_matrix, addons.",
                statusCode: StatusCodes.Status400BadRequest);
        }

        var form = await request.ReadFormAsync(cancellationToken);
        var files = new ImportFiles(
            await ReadFileAsync(form, "places", cancellationToken),
            await ReadFileAsync(form, "drive_times", cancellationToken),
            await ReadFileAsync(form, "routes", cancellationToken),
            await ReadFileAsync(form, "route_stops", cancellationToken),
            await ReadFileAsync(form, "price_matrix", cancellationToken),
            await ReadFileAsync(form, "addons", cancellationToken));
        if (files.IsEmpty)
        {
            return TypedResults.Problem(
                title: "No seed files attached.",
                statusCode: StatusCodes.Status400BadRequest);
        }

        var report = await importer.ImportAsync(files, dryRun, cancellationToken);
        return report.HasErrors
            ? TypedResults.Json(report, statusCode: StatusCodes.Status422UnprocessableEntity)
            : TypedResults.Ok(report);
    }

    private static async Task<string?> ReadFileAsync(
        IFormCollection form, string name, CancellationToken cancellationToken)
    {
        // Accepted under the field name or the canonical file name.
        var file = form.Files.GetFile(name)
            ?? form.Files.FirstOrDefault(f => f.FileName == $"{name}.csv");
        if (file is null)
        {
            return null;
        }

        using var reader = new StreamReader(file.OpenReadStream());
        return await reader.ReadToEndAsync(cancellationToken);
    }
}
