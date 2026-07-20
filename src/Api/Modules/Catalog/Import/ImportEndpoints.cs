using Api.Infrastructure.Uploads;
using Api.Modules.Identity;
using System.Text;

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
        var uploadError = ValidateUploads(form.Files);
        if (uploadError is not null)
        {
            return InvalidUpload(uploadError);
        }

        Dictionary<string, string> contents;
        try
        {
            contents = await ReadFilesAsync(form.Files, cancellationToken);
        }
        catch (DecoderFallbackException)
        {
            return InvalidUpload("CSV files must contain valid UTF-8 text.");
        }
        catch (InvalidCatalogUploadException exception)
        {
            return InvalidUpload(exception.Message);
        }

        var files = new ImportFiles(
            contents.GetValueOrDefault("places"),
            contents.GetValueOrDefault("drive_times"),
            contents.GetValueOrDefault("routes"),
            contents.GetValueOrDefault("route_stops"),
            contents.GetValueOrDefault("price_matrix"),
            contents.GetValueOrDefault("addons"));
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

    private static string? ValidateUploads(IFormFileCollection files)
    {
        if (files.Count > MultipartUploadLimits.CatalogImportFileCount)
        {
            return $"At most {MultipartUploadLimits.CatalogImportFileCount} catalog files are accepted.";
        }
        if (files.Sum(file => file.Length) > MultipartUploadLimits.CatalogImportTotalBytes)
        {
            return $"Catalog files exceed the aggregate limit of "
                + $"{MultipartUploadLimits.CatalogImportTotalBytes} bytes.";
        }

        var names = new HashSet<string>(StringComparer.Ordinal);
        foreach (var file in files)
        {
            var name = CatalogImportUploadRules.LogicalName(file);
            if (name is null)
            {
                return $"File '{file.FileName}' is not a recognized catalog file.";
            }
            if (!names.Add(name))
            {
                return $"Catalog file '{name}.csv' was attached more than once.";
            }

            var error = CatalogImportUploadRules.ValidateFile(file);
            if (error is not null)
            {
                return error;
            }
        }

        return null;
    }

    private static async Task<Dictionary<string, string>> ReadFilesAsync(
        IFormFileCollection files,
        CancellationToken cancellationToken)
    {
        var contents = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var file in files)
        {
            var name = CatalogImportUploadRules.LogicalName(file)!;
            var content = await CatalogImportUploadRules.ReadUtf8Async(file, cancellationToken);
            var error = CatalogImportUploadRules.ValidateText(content);
            if (error is not null)
            {
                throw new InvalidCatalogUploadException(error);
            }

            contents.Add(name, content);
        }

        return contents;
    }

    private static IResult InvalidUpload(string detail) => TypedResults.Problem(
        title: "Catalog upload rejected.",
        detail: detail,
        statusCode: StatusCodes.Status400BadRequest);

    private sealed class InvalidCatalogUploadException(string message) : Exception(message);
}
