using System.Text.Json;
using Api.Modules.Payments;
using FluentAssertions;

namespace Api.Tests;

public sealed class FlittSignatureTests
{
    [Fact]
    public void Generate_ShouldHashDocumentedCanonicalCheckoutString()
    {
        var parameters = new Dictionary<string, object?>
        {
            ["server_callback_url"] = "http://myshop/callback/",
            ["order_id"] = "TestOrder2",
            ["currency"] = "GEL",
            ["merchant_id"] = 1549901,
            ["order_desc"] = "Test payment",
            ["amount"] = 1000,
        };

        var signature = FlittSignature.Generate("test", parameters);

        signature.Should().Be("cd0edb710cbbdb6c2a4d965cdb91fdfabc343215");
    }

    [Fact]
    public void Generate_ShouldIgnoreEmptyAndSignatureFields_ButKeepNumericZero()
    {
        var parameters = new Dictionary<string, object?>
        {
            ["z"] = string.Empty,
            ["b"] = 0,
            ["a"] = null,
            ["signature"] = "not-part-of-the-signature",
            ["response_signature_string"] = "also-excluded",
        };
        var expected = FlittSignature.Generate("sandbox-secret", new Dictionary<string, object?>
        {
            ["b"] = 0,
        });

        FlittSignature.Generate("sandbox-secret", parameters).Should().Be(expected);
    }

    [Fact]
    public void Verify_ShouldAcceptJsonScalarsAndRejectChangedValues()
    {
        var fields = new Dictionary<string, object?>
        {
            ["merchant_id"] = 1549901,
            ["order_id"] = "etiki-p42",
            ["reversal_amount"] = "0",
            ["response_signature_string"] = "masked diagnostic value",
        };
        fields["signature"] = FlittSignature.Generate("sandbox-secret", fields);
        using var valid = JsonDocument.Parse(JsonSerializer.Serialize(fields));

        FlittSignature.Verify("sandbox-secret", valid.RootElement).Should().BeTrue();

        fields["order_id"] = "etiki-p43";
        using var changed = JsonDocument.Parse(JsonSerializer.Serialize(fields));
        FlittSignature.Verify("sandbox-secret", changed.RootElement).Should().BeFalse();
    }
}
