namespace Api.Infrastructure.Uploads;

public static class MultipartUploadLimits
{
    public const long CatalogImportFileBytes = 2 * 1024 * 1024;

    public const int CatalogImportFileCount = 6;

    public const long CatalogImportTotalBytes = CatalogImportFileBytes * CatalogImportFileCount;

    public const long FramingAllowanceBytes = 1024 * 1024;
}
