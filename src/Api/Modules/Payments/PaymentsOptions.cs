namespace Api.Modules.Payments;

public static class PaymentProviderNames
{
    public const string Fake = "fake";
    public const string Flitt = "flitt";
}

public sealed class PaymentsOptions
{
    public const string SectionName = "Payments";

    public string Provider { get; set; } = PaymentProviderNames.Fake;
}

public sealed class FakePaymentGatewayOptions
{
    public const string SectionName = "Payments:Fake";

    public string Outcome { get; set; } = FakePaymentOutcomes.Success;
}

public sealed class FlittPaymentGatewayOptions
{
    public const string SectionName = "Payments:Flitt";

    public long MerchantId { get; set; }

    public string PaymentSecret { get; set; } = string.Empty;
}

public static class FakePaymentOutcomes
{
    public const string Success = "success";
    public const string Failure = "failure";
}
