using Api.Domain;
using Api.Modules.Payments;
using FluentAssertions;
using Microsoft.Extensions.Options;

namespace Api.Tests;

public sealed class FakePaymentGatewayTests
{
    [Fact]
    public async Task CreateAsync_ShouldReturnStableProviderReferenceAndLocalCheckoutUrl()
    {
        var gateway = CreateGateway(FakePaymentOutcomes.Success);

        var result = await gateway.CreateAsync(new CreatePaymentGatewayRequest(
            42,
            12_500,
            new Uri("https://example.test/payment/result"),
            new Uri("https://example.test/api/v1/payments/callback")));

        result.ProviderReference.Should().Be("fake-p42");
        result.RedirectUrl.Should().Be(new Uri("/api/v1/payments/fake/checkout/42", UriKind.Relative));
    }

    [Fact]
    public async Task ResolveCallbackAsync_ShouldAuthorize_WhenConfiguredForSuccess()
    {
        var gateway = CreateGateway(FakePaymentOutcomes.Success);

        var result = await gateway.ResolveCallbackAsync("""{"paymentId":42,"amountTetri":12500}""");

        result.Should().Be(new PaymentCallbackResolution(
            "fake-p42",
            PaymentStatus.Authorized,
            12_500,
            "GEL"));
    }

    [Fact]
    public async Task ResolveCallbackAsync_ShouldFail_WhenConfiguredForFailure()
    {
        var gateway = CreateGateway(FakePaymentOutcomes.Failure);

        var result = await gateway.ResolveCallbackAsync("""{"paymentId":42,"amountTetri":12500}""");

        result.Should().Be(new PaymentCallbackResolution(
            "fake-p42",
            PaymentStatus.Failed,
            12_500,
            "GEL"));
    }

    [Fact]
    public async Task ResolveCallbackAsync_ShouldRejectMalformedPayload()
    {
        var gateway = CreateGateway(FakePaymentOutcomes.Success);

        var act = () => gateway.ResolveCallbackAsync("not-json");

        await act.Should().ThrowAsync<PaymentGatewayException>();
    }

    [Fact]
    public async Task CaptureAsync_ShouldPreserveSeparatePreauthorizationStep()
    {
        var gateway = CreateGateway(FakePaymentOutcomes.Success);

        var result = await gateway.CaptureAsync(new CapturePaymentGatewayRequest("fake-p42", 12_500));

        result.Status.Should().Be(PaymentStatus.Captured);
    }

    [Fact]
    public async Task CaptureAsync_ShouldThrow_WhenConfiguredForFailure()
    {
        var gateway = CreateGateway(FakePaymentOutcomes.Failure);

        var act = () => gateway.CaptureAsync(new CapturePaymentGatewayRequest("fake-p42", 12_500));

        await act.Should().ThrowAsync<PaymentGatewayException>();
    }

    [Theory]
    [InlineData(FakePaymentOutcomes.Success, RefundStatus.Succeeded, "fake-r7")]
    [InlineData(FakePaymentOutcomes.Failure, RefundStatus.Failed, null)]
    public async Task RefundAsync_ShouldReturnConfiguredOutcome(
        string outcome,
        RefundStatus expectedStatus,
        string? expectedReference)
    {
        var gateway = CreateGateway(outcome);

        var result = await gateway.RefundAsync(new RefundPaymentGatewayRequest(
            7,
            "fake-p42",
            12_500,
            12_500,
            PaymentStatus.Authorized));

        result.Should().Be(new PaymentRefundResult(expectedStatus, expectedReference));
    }

    [Fact]
    public async Task GetRefundStatusAsync_ShouldReturnOnlyARecordedReversal()
    {
        var gateway = CreateGateway(FakePaymentOutcomes.Success);

        var request = new PaymentRefundStatusRequest(
            7,
            "fake-p42",
            12_500,
            12_500);

        (await gateway.GetRefundStatusAsync(request)).Status.Should().Be(RefundStatus.Initiated);
        await gateway.RefundAsync(new RefundPaymentGatewayRequest(
            7,
            "fake-p42",
            12_500,
            12_500,
            PaymentStatus.Authorized));
        var result = await gateway.GetRefundStatusAsync(request);

        result.Should().Be(new PaymentRefundResult(RefundStatus.Succeeded, "fake-r7"));
    }

    [Fact]
    public async Task GetStatusAsync_ShouldReflectCaptureAndReversalOperations()
    {
        var gateway = CreateGateway(FakePaymentOutcomes.Success);
        await gateway.CreateAsync(new CreatePaymentGatewayRequest(
            42,
            12_500,
            new Uri("https://example.test/payment/result"),
            new Uri("https://example.test/api/v1/payments/callback")));
        await gateway.ResolveCallbackAsync("""{"paymentId":42,"amountTetri":12500}""");
        await gateway.CaptureAsync(new CapturePaymentGatewayRequest("fake-p42", 12_500));
        await gateway.RefundAsync(new RefundPaymentGatewayRequest(
            7,
            "fake-p42",
            6_250,
            12_500,
            PaymentStatus.Captured));

        var result = await gateway.GetStatusAsync("fake-p42");

        result.Should().Be(new PaymentGatewayStatus(
            "fake-p42",
            PaymentStatus.Captured,
            12_500,
            "GEL",
            6_250));
    }

    private static FakePaymentGateway CreateGateway(string outcome) =>
        new(Options.Create(new FakePaymentGatewayOptions { Outcome = outcome }));
}
