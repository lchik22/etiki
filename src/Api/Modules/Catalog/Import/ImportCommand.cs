namespace Api.Modules.Catalog.Import;

/// <summary>
/// Command-line entry for the catalog importer:
/// <c>dotnet run --project src/Api -- import &lt;directory&gt; [--dry-run]</c>.
/// Reads the well-known seed file names from the directory, prints the report,
/// and exits non-zero when validation fails. The database must already be
/// migrated (the API applies migrations at startup).
/// </summary>
public static class ImportCommand
{
    public static bool Matches(string[] args) => args.Length > 0 && args[0] == "import";

    public static async Task<int> RunAsync(IServiceProvider services, string[] args)
    {
        var directory = args.Skip(1).FirstOrDefault(a => !a.StartsWith("--"));
        if (directory is null || !Directory.Exists(directory))
        {
            Console.Error.WriteLine("Usage: import <directory> [--dry-run]");
            Console.Error.WriteLine("The directory must contain one or more of: places.csv, "
                + "drive_times.csv, routes.csv, route_stops.csv, price_matrix.csv, addons.csv");
            return 64;
        }

        var dryRun = args.Contains("--dry-run");
        var files = new ImportFiles(
            await ReadIfExistsAsync(directory, "places.csv"),
            await ReadIfExistsAsync(directory, "drive_times.csv"),
            await ReadIfExistsAsync(directory, "routes.csv"),
            await ReadIfExistsAsync(directory, "route_stops.csv"),
            await ReadIfExistsAsync(directory, "price_matrix.csv"),
            await ReadIfExistsAsync(directory, "addons.csv"));
        if (files.IsEmpty)
        {
            Console.Error.WriteLine($"No seed files found in {directory}.");
            return 64;
        }

        using var scope = services.CreateScope();
        var importer = scope.ServiceProvider.GetRequiredService<CatalogImporter>();
        var report = await importer.ImportAsync(files, dryRun, CancellationToken.None);

        foreach (var file in report.Files)
        {
            Console.WriteLine(
                $"{file.File}: {file.Created} created, {file.Updated} updated, "
                + $"{file.Unchanged} unchanged, {file.Deleted} deleted");
            foreach (var error in file.Errors)
            {
                Console.WriteLine($"  ERROR {error}");
            }
        }

        if (report.HasErrors)
        {
            Console.WriteLine("Validation failed — nothing was imported.");
            return 1;
        }

        Console.WriteLine(report.Applied ? "Import applied." : "Dry run — nothing was written.");
        return 0;
    }

    private static async Task<string?> ReadIfExistsAsync(string directory, string fileName)
    {
        var path = Path.Combine(directory, fileName);
        return File.Exists(path) ? await File.ReadAllTextAsync(path) : null;
    }
}
