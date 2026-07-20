using System.Text;
using Api.Infrastructure.Uploads;
using Api.Modules.Catalog.Import;
using FluentAssertions;
using Microsoft.AspNetCore.Http;

namespace Api.Tests;

public sealed class CatalogImportUploadRulesTests
{
    [Fact]
    public void ValidateFile_ShouldRejectNonCsvExtension()
    {
        var file = FormFile("addons.exe", "code,name_en");

        CatalogImportUploadRules.ValidateFile(file).Should().Contain(".csv extension");
    }

    [Fact]
    public void ValidateFile_ShouldRejectOversizedFile()
    {
        var file = new FormFile(
            Stream.Null,
            0,
            MultipartUploadLimits.CatalogImportFileBytes + 1,
            "addons",
            "addons.csv");

        CatalogImportUploadRules.ValidateFile(file).Should().Contain("maximum size");
    }

    [Fact]
    public void ValidateText_ShouldRejectBinaryControlCharacters()
    {
        CatalogImportUploadRules.ValidateText("code,name\nchild-seat,Child\0Seat")
            .Should().Contain("binary control");
    }

    [Fact]
    public async Task ReadUtf8_ShouldRejectInvalidEncoding()
    {
        var bytes = new byte[] { 0x63, 0x6f, 0x64, 0x65, 0x0a, 0xff };
        var file = new FormFile(new MemoryStream(bytes), 0, bytes.Length, "addons", "addons.csv");

        var act = () => CatalogImportUploadRules.ReadUtf8Async(file, CancellationToken.None);

        await act.Should().ThrowAsync<DecoderFallbackException>();
    }

    private static IFormFile FormFile(string fileName, string content)
    {
        var bytes = Encoding.UTF8.GetBytes(content);
        return new FormFile(new MemoryStream(bytes), 0, bytes.Length, "addons", fileName);
    }
}
