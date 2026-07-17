using SixLabors.ImageSharp;
using SixLabors.ImageSharp.Processing;

namespace Api.Modules.Ops;

/// <summary>
/// One webp rendition of an uploaded image; the stream is positioned at 0.
/// <see cref="Width"/> is the breakpoint the rendition serves, which becomes
/// part of its storage key; the encoded image can be narrower when the source
/// could not fill the breakpoint.
/// </summary>
public sealed record ImageVariant(int Width, MemoryStream Content) : IDisposable
{
    public void Dispose() => Content.Dispose();
}

/// <summary>
/// Re-encodes an uploaded image as webp at standard display widths (srcset
/// breakpoints). Every breakpoint is always produced so variant keys are the
/// same for every image set — consumers derive srcset URLs from the original
/// key by naming rule alone. Images are never upscaled: a breakpoint the
/// source cannot fill carries the source-width rendition, encoded once and
/// reused. Orientation is baked in and metadata is dropped — EXIF from a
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

        var encodedByPixelWidth = new Dictionary<int, byte[]>();
        var variants = new List<ImageVariant>();
        foreach (var target in TargetWidths)
        {
            var pixelWidth = Math.Min(target, image.Width);
            if (!encodedByPixelWidth.TryGetValue(pixelWidth, out var encoded))
            {
                // Height 0 = derive from the aspect ratio.
                using var scaled = image.Clone(x => x.Resize(pixelWidth, 0));
                var content = new MemoryStream();
                await scaled.SaveAsWebpAsync(content, cancellationToken);
                encoded = content.ToArray();
                encodedByPixelWidth[pixelWidth] = encoded;
            }

            variants.Add(new ImageVariant(target, new MemoryStream(encoded)));
        }

        return variants;
    }
}
