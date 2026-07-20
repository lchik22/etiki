namespace Api.Modules.Notifications;

/// <summary>
/// Seller identity printed on payment receipts. Placeholder values keep the
/// required fields visible until the merchant's accountant supplies the final
/// legal wording.
/// </summary>
public sealed class ReceiptOptions
{
    public const string SectionName = "Receipt";

    public string SellerLegalName { get; set; } = "TODO(lasha)";

    public string SellerTaxId { get; set; } = "TODO(lasha)";

    public string SellerLegalAddress { get; set; } = "TODO(lasha)";
}
