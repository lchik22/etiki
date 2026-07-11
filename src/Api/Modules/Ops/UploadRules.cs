namespace Api.Modules.Ops;

/// <summary>
/// Upload acceptance rules: extension allowlist, size cap, and content sniffing.
/// The leading bytes must prove the file is what its extension claims — renaming
/// a file never gets it into a bucket.
/// </summary>
public static class UploadRules
{
    /// <summary>Leading bytes <see cref="Validate"/> needs to sniff every supported format.</summary>
    public const int HeaderLength = 12;

    public static readonly string[] ImageExtensions = [".jpg", ".jpeg", ".png", ".webp"];

    public static readonly string[] DocumentExtensions = [".pdf", ".jpg", ".jpeg", ".png"];

    /// <summary>Returns a rejection reason, or null when the upload is acceptable.</summary>
    public static string? Validate(
        string fileName,
        long length,
        ReadOnlySpan<byte> header,
        string[] allowedExtensions,
        long maxBytes)
    {
        var extension = Path.GetExtension(fileName).ToLowerInvariant();
        if (!allowedExtensions.Contains(extension))
        {
            return $"File type '{extension}' is not allowed.";
        }

        if (length == 0)
        {
            return "File is empty.";
        }

        if (length > maxBytes)
        {
            return $"File exceeds the maximum size of {maxBytes} bytes.";
        }

        if (!HeaderMatchesExtension(extension, header))
        {
            return "File content does not match its extension.";
        }

        return null;
    }

    public static string ContentTypeFor(string fileName) =>
        Path.GetExtension(fileName).ToLowerInvariant() switch
        {
            ".jpg" or ".jpeg" => "image/jpeg",
            ".png" => "image/png",
            ".webp" => "image/webp",
            ".pdf" => "application/pdf",
            _ => "application/octet-stream",
        };

    private static bool HeaderMatchesExtension(string extension, ReadOnlySpan<byte> header) =>
        extension switch
        {
            ".jpg" or ".jpeg" => header.Length >= 3
                && header[0] == 0xFF && header[1] == 0xD8 && header[2] == 0xFF,
            ".png" => header.Length >= 8
                && header[..8].SequenceEqual((ReadOnlySpan<byte>)[0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A]),
            // RIFF container with a WEBP form type at offset 8.
            ".webp" => header.Length >= 12
                && header[..4].SequenceEqual("RIFF"u8) && header[8..12].SequenceEqual("WEBP"u8),
            ".pdf" => header.Length >= 5 && header[..5].SequenceEqual("%PDF-"u8),
            _ => false,
        };
}
