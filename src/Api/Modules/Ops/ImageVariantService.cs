using SixLabors.ImageSharp;
using SixLabors.ImageSharp.Processing;

namespace Api.Modules.Ops;

/// <summary>One webp rendition of an uploaded image; the stream is positioned at 0.</summary>
public sealed record ImageVariant(int Width, MemoryStream Content) : IDisposable
{
    public void Dispose() => Content.Dispose();
}

/// <summary>
/// Re-encodes an uploaded image as webp at standard display widths (srcset
/// breakpoints). Images are never upscaled: target widths are clamped to the
/// source width. Orientation is baked in and metadata is dropped — EXIF from a
/// phone camera can carry GPS coordinates.
/// </summary>
public sealed class ImageVariantService
{
    public static readonly int[] TargetWidths = [400, 800, 1600];

    /// <exception cref="ImageFormatException">The stream is not a decodable image.</exception>
    public async Task<List<ImageVariant>> CreateVariantsAsync(
        Stream source, CancellationToken cancellationToken)
    {
        using var image = await Image.LoadAsync(source, cancellationToken);
        image.Mutate(x => x.AutoOrient());
        image.Metadata.ExifProfile = null;
        image.Metadata.XmpProfile = null;
        image.Metadata.IptcProfile = null;

        var widths = TargetWidths
            .Select(width => Math.Min(width, image.Width))
            .Distinct()
            .OrderBy(width => width);

        var variants = new List<ImageVariant>();
        foreach (var width in widths)
        {
            // Height 0 = derive from the aspect ratio.
            using var scaled = image.Clone(x => x.Resize(width, 0));
            var content = new MemoryStream();
            await scaled.SaveAsWebpAsync(content, cancellationToken);
            content.Position = 0;
            variants.Add(new ImageVariant(width, content));
        }

        return variants;
    }
}
