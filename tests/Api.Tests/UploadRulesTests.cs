using Api.Modules.Ops;
using FluentAssertions;

namespace Api.Tests;

public class UploadRulesTests
{
    private const long MaxBytes = 1024;

    private static readonly byte[] PngHeader =
        [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A, 0x00, 0x00, 0x00, 0x0D];

    private static readonly byte[] JpegHeader =
        [0xFF, 0xD8, 0xFF, 0xE0, 0x00, 0x10, 0x4A, 0x46, 0x49, 0x46, 0x00, 0x01];

    private static readonly byte[] WebpHeader =
        [.. "RIFF"u8.ToArray(), 0x24, 0x00, 0x00, 0x00, .. "WEBP"u8.ToArray()];

    private static readonly byte[] PdfHeader = [.. "%PDF-1.7\n%\xE2\xE3"u8.ToArray()];

    public static TheoryData<string, byte[]> MatchingUploads => new()
    {
        { "photo.png", PngHeader },
        { "photo.jpg", JpegHeader },
        { "photo.jpeg", JpegHeader },
        { "photo.webp", WebpHeader },
    };

    [Theory]
    [MemberData(nameof(MatchingUploads))]
    public void Validate_ShouldAccept_WhenContentMatchesExtension(string fileName, byte[] header)
    {
        var error = UploadRules.Validate(
            fileName, 512, header, UploadRules.ImageExtensions, MaxBytes);
        error.Should().BeNull();
    }

    [Fact]
    public void Validate_ShouldAcceptPdf_ForDocumentUploads()
    {
        var error = UploadRules.Validate(
            "identity.pdf", 512, PdfHeader, UploadRules.DocumentExtensions, MaxBytes);
        error.Should().BeNull();
    }

    [Fact]
    public void Validate_ShouldTreatExtensionCaseInsensitively()
    {
        var error = UploadRules.Validate(
            "PHOTO.PNG", 512, PngHeader, UploadRules.ImageExtensions, MaxBytes);
        error.Should().BeNull();
    }

    [Fact]
    public void Validate_ShouldReject_WhenExtensionIsNotAllowed()
    {
        var error = UploadRules.Validate(
            "script.exe", 512, PngHeader, UploadRules.ImageExtensions, MaxBytes);
        error.Should().Contain("not allowed");
    }

    [Fact]
    public void Validate_ShouldReject_WhenPdfIsUploadedAsImage()
    {
        var error = UploadRules.Validate(
            "photo.pdf", 512, PdfHeader, UploadRules.ImageExtensions, MaxBytes);
        error.Should().Contain("not allowed");
    }

    [Fact]
    public void Validate_ShouldReject_WhenContentDoesNotMatchExtension()
    {
        var error = UploadRules.Validate(
            "photo.png", 512, JpegHeader, UploadRules.ImageExtensions, MaxBytes);
        error.Should().Contain("does not match");
    }

    [Fact]
    public void Validate_ShouldReject_WhenContentIsTooShortToSniff()
    {
        var error = UploadRules.Validate(
            "photo.png", 3, PngHeader.AsSpan(0, 3), UploadRules.ImageExtensions, MaxBytes);
        error.Should().Contain("does not match");
    }

    [Fact]
    public void Validate_ShouldReject_WhenFileExceedsSizeCap()
    {
        var error = UploadRules.Validate(
            "photo.png", MaxBytes + 1, PngHeader, UploadRules.ImageExtensions, MaxBytes);
        error.Should().Contain("maximum size");
    }

    [Fact]
    public void Validate_ShouldReject_WhenFileIsEmpty()
    {
        var error = UploadRules.Validate(
            "photo.png", 0, [], UploadRules.ImageExtensions, MaxBytes);
        error.Should().Contain("empty");
    }
}
