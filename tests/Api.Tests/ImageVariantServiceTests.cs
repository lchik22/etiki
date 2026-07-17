using Api.Modules.Ops;
using FluentAssertions;
using SixLabors.ImageSharp;
using SixLabors.ImageSharp.PixelFormats;

namespace Api.Tests;

public class ImageVariantServiceTests
{
    private readonly ImageVariantService _service = new();

    [Fact]
    public async Task CreateVariants_ShouldServeEveryBreakpoint_AndClampContentToSourceWidth()
    {
        using var source = await CreatePngAsync(1200, 800);

        var variants = await _service.CreateVariantsAsync(source, CancellationToken.None);

        try
        {
            // Breakpoint names are stable regardless of the source's pixel
            // width; the content of a breakpoint the source cannot fill is
            // the source-width rendition, never an upscale.
            variants.Select(v => v.Width).Should().Equal(400, 800, 1600);
            var pixelWidths = new List<int>();
            foreach (var variant in variants)
            {
                var info = await Image.IdentifyAsync(variant.Content);
                variant.Content.Position = 0;
                pixelWidths.Add(info.Width);
            }

            pixelWidths.Should().Equal(400, 800, 1200);
        }
        finally
        {
            variants.ForEach(v => v.Dispose());
        }
    }

    [Fact]
    public async Task CreateVariants_ShouldServeEveryBreakpoint_WhenSourceIsSmallerThanAllTargets()
    {
        using var source = await CreatePngAsync(300, 200);

        var variants = await _service.CreateVariantsAsync(source, CancellationToken.None);

        try
        {
            variants.Select(v => v.Width).Should().Equal(400, 800, 1600);
            foreach (var variant in variants)
            {
                var info = await Image.IdentifyAsync(variant.Content);
                variant.Content.Position = 0;
                info.Width.Should().Be(300);
            }
        }
        finally
        {
            variants.ForEach(v => v.Dispose());
        }
    }

    [Fact]
    public async Task CreateVariants_ShouldEncodeWebp()
    {
        using var source = await CreatePngAsync(500, 500);

        var variants = await _service.CreateVariantsAsync(source, CancellationToken.None);

        try
        {
            foreach (var variant in variants)
            {
                var header = new byte[12];
                variant.Content.ReadExactly(header);
                variant.Content.Position = 0;
                header[..4].Should().Equal("RIFF"u8.ToArray());
                header[8..].Should().Equal("WEBP"u8.ToArray());
            }
        }
        finally
        {
            variants.ForEach(v => v.Dispose());
        }
    }

    [Fact]
    public async Task CreateVariants_ShouldThrow_WhenStreamIsNotAnImage()
    {
        using var source = new MemoryStream("definitely not an image"u8.ToArray());

        var act = () => _service.CreateVariantsAsync(source, CancellationToken.None);

        await act.Should().ThrowAsync<ImageFormatException>();
    }

    private static async Task<MemoryStream> CreatePngAsync(int width, int height)
    {
        using var image = new Image<Rgba32>(width, height);
        var stream = new MemoryStream();
        await image.SaveAsPngAsync(stream);
        stream.Position = 0;
        return stream;
    }
}
