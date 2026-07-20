using System.Collections.Concurrent;
using System.Text.Json;
using Api.Domain;
using Microsoft.Extensions.Options;

namespace Api.Modules.Payments;

/// <summary>
/// Deterministic local/test gateway. It preserves the production preauthorization
/// shape: a successful callback authorizes first and capture is a separate call.
/// </summary>
public sealed class FakePaymentGateway(IOptions<FakePaymentGatewayOptions> options) : IPaymentGateway
{
    private readonly ConcurrentDictionary<long, PaymentRefundResult> _refunds = new();

    private readonly bool _succeeds = string.Equals(
        options.Value.Outcome,
        FakePaymentOutcomes.Success,
        StringComparison.OrdinalIgnoreCase);

    public string Provider => PaymentProviderNames.Fake;

    public Task<PaymentCheckoutSession> CreateAsync(
        CreatePaymentGatewayRequest request,
        CancellationToken cancellationToken = default)
    {
        ValidatePositive(request.PaymentId, nameof(request.PaymentId));
        ValidatePositive(request.AmountTetri, nameof(request.AmountTetri));
        cancellationToken.ThrowIfCancellationRequested();

        var providerReference = ProviderReference(request.PaymentId);
        var redirectUrl = new Uri($"/api/v1/payments/fake/checkout/{request.PaymentId}", UriKind.Relative);
        return Task.FromResult(new PaymentCheckoutSession(redirectUrl, providerReference));
    }

    public Task<PaymentCallbackResolution> ResolveCallbackAsync(
        string rawPayload,
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();

        FakeCallback? callback;
        try
        {
            callback = JsonSerializer.Deserialize<FakeCallback>(rawPayload, JsonSerializerOptions.Web);
        }
        catch (JsonException exception)
        {
            throw new PaymentCallbackAuthenticationException(
                "Fake payment callback body is invalid.",
                exception);
        }

        if (callback is null || callback.PaymentId <= 0 || callback.AmountTetri <= 0)
        {
            throw new PaymentCallbackAuthenticationException(
                "Fake payment callback requires positive paymentId and amountTetri values.");
        }

        return Task.FromResult(new PaymentCallbackResolution(
            ProviderReference(callback.PaymentId),
            _succeeds ? PaymentStatus.Authorized : PaymentStatus.Failed,
            callback.AmountTetri,
            "GEL"));
    }

    public Task<PaymentCaptureResult> CaptureAsync(
        CapturePaymentGatewayRequest request,
        CancellationToken cancellationToken = default)
    {
        ValidateReference(request.ProviderReference);
        ValidatePositive(request.AmountTetri, nameof(request.AmountTetri));
        cancellationToken.ThrowIfCancellationRequested();

        if (!_succeeds)
        {
            throw new PaymentGatewayException("Fake payment capture failed by configuration.");
        }

        return Task.FromResult(new PaymentCaptureResult(PaymentStatus.Captured));
    }

    public Task<PaymentRefundResult> RefundAsync(
        RefundPaymentGatewayRequest request,
        CancellationToken cancellationToken = default)
    {
        ValidatePositive(request.RefundId, nameof(request.RefundId));
        ValidateReference(request.ProviderReference);
        ValidatePositive(request.AmountTetri, nameof(request.AmountTetri));
        ValidatePositive(request.PaymentAmountTetri, nameof(request.PaymentAmountTetri));
        if (request.AmountTetri > request.PaymentAmountTetri)
        {
            throw new ArgumentOutOfRangeException(
                nameof(request.AmountTetri),
                "Refund amount cannot exceed the payment amount.");
        }
        if (request.CurrentPaymentStatus == PaymentStatus.Authorized
            && request.AmountTetri != request.PaymentAmountTetri)
        {
            throw new ArgumentException(
                "An uncaptured authorization can only be reversed in full.",
                nameof(request));
        }
        if (request.CurrentPaymentStatus is not PaymentStatus.Authorized and not PaymentStatus.Captured)
        {
            throw new ArgumentException(
                "Only authorized or captured payments can be reversed.",
                nameof(request));
        }
        cancellationToken.ThrowIfCancellationRequested();

        var result = _succeeds
            ? new PaymentRefundResult(RefundStatus.Succeeded, $"fake-r{request.RefundId}")
            : new PaymentRefundResult(RefundStatus.Failed, null);
        return Task.FromResult(_refunds.GetOrAdd(request.RefundId, result));
    }

    public Task<PaymentRefundResult> GetRefundStatusAsync(
        PaymentRefundStatusRequest request,
        CancellationToken cancellationToken = default)
    {
        ValidatePositive(request.RefundId, nameof(request.RefundId));
        ValidateReference(request.ProviderReference);
        ValidatePositive(request.ExpectedReversedAmountTetri, nameof(request.ExpectedReversedAmountTetri));
        ValidatePositive(request.PaymentAmountTetri, nameof(request.PaymentAmountTetri));
        if (request.ExpectedReversedAmountTetri > request.PaymentAmountTetri)
        {
            throw new ArgumentOutOfRangeException(
                nameof(request.ExpectedReversedAmountTetri),
                "Expected reversed amount cannot exceed the payment amount.");
        }
        cancellationToken.ThrowIfCancellationRequested();

        return Task.FromResult(_refunds.TryGetValue(request.RefundId, out var result)
            ? result
            : new PaymentRefundResult(RefundStatus.Initiated, null));
    }

    private static string ProviderReference(long paymentId) => $"fake-p{paymentId}";

    private static void ValidateReference(string providerReference)
    {
        if (string.IsNullOrWhiteSpace(providerReference))
        {
            throw new ArgumentException("Provider reference is required.", nameof(providerReference));
        }
    }

    private static void ValidatePositive(long value, string parameterName)
    {
        if (value <= 0)
        {
            throw new ArgumentOutOfRangeException(parameterName, "Value must be positive.");
        }
    }

    private sealed record FakeCallback(long PaymentId, int AmountTetri);
}
