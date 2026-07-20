using System.Text;
using Api.Infrastructure.Uploads;

namespace Api.Modules.Catalog.Import;

public static class CatalogImportUploadRules
{
    public static readonly string[] FileNames =
        ["places", "drive_times", "routes", "route_stops", "price_matrix", "addons"];

    public static string? ValidateFile(IFormFile file)
    {
        if (!string.Equals(Path.GetExtension(file.FileName), ".csv", StringComparison.OrdinalIgnoreCase))
        {
            return $"File '{file.FileName}' must have a .csv extension.";
        }
        if (file.Length == 0)
        {
            return $"File '{file.FileName}' is empty.";
        }
        if (file.Length > MultipartUploadLimits.CatalogImportFileBytes)
        {
            return $"File '{file.FileName}' exceeds the maximum size of "
                + $"{MultipartUploadLimits.CatalogImportFileBytes} bytes.";
        }

        return null;
    }

    public static string? LogicalName(IFormFile file)
    {
        if (FileNames.Contains(file.Name, StringComparer.Ordinal))
        {
            return file.Name;
        }

        var baseName = Path.GetFileNameWithoutExtension(file.FileName);
        return FileNames.Contains(baseName, StringComparer.Ordinal) ? baseName : null;
    }

    public static string? ValidateText(string content)
    {
        var hasInvalidControl = content.Any(character =>
            char.IsControl(character) && character is not '\r' and not '\n' and not '\t');
        return hasInvalidControl
            ? "CSV files must be UTF-8 text without binary control characters."
            : null;
    }

    public static async Task<string> ReadUtf8Async(
        IFormFile file,
        CancellationToken cancellationToken)
    {
        await using var stream = file.OpenReadStream();
        using var reader = new StreamReader(
            stream,
            new UTF8Encoding(encoderShouldEmitUTF8Identifier: false, throwOnInvalidBytes: true),
            detectEncodingFromByteOrderMarks: false);
        return await reader.ReadToEndAsync(cancellationToken);
    }
}
