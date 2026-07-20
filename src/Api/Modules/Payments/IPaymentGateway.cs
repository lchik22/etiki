using Api.Domain;

namespace Api.Modules.Payments;

/// <summary>
/// Provider boundary for hosted checkout and the operations that follow it.
/// Requests contain identifiers and money only; traveler data never crosses
/// this boundary.
/// </summary>
public interface IPaymentGateway
{
    string Provider { get; }

    Task<PaymentCheckoutSession> CreateAsync(
        CreatePaymentGatewayRequest request,
        CancellationToken cancellationToken = default);

    Task<PaymentCallbackResolution> ResolveCallbackAsync(
        string rawPayload,
        CancellationToken cancellationToken = default);

    Task<PaymentCaptureResult> CaptureAsync(
        CapturePaymentGatewayRequest request,
        CancellationToken cancellationToken = default);

    Task<PaymentRefundResult> RefundAsync(
        RefundPaymentGatewayRequest request,
        CancellationToken cancellationToken = default);

    Task<PaymentRefundResult> GetRefundStatusAsync(
        PaymentRefundStatusRequest request,
        CancellationToken cancellationToken = default);

    Task<PaymentGatewayStatus> GetStatusAsync(
        string providerReference,
        CancellationToken cancellationToken = default);
}

public sealed record CreatePaymentGatewayRequest(
    long PaymentId,
    int AmountTetri,
    Uri ResponseUrl,
    Uri CallbackUrl);

public sealed record PaymentCheckoutSession(Uri RedirectUrl, string ProviderReference);

public sealed record PaymentCallbackResolution(
    string ProviderReference,
    PaymentStatus Status,
    int AmountTetri,
    string Currency);

public sealed record CapturePaymentGatewayRequest(string ProviderReference, int AmountTetri);

public sealed record PaymentCaptureResult(PaymentStatus Status);

public sealed record RefundPaymentGatewayRequest(
    long RefundId,
    string ProviderReference,
    int AmountTetri,
    int PaymentAmountTetri,
    PaymentStatus CurrentPaymentStatus);

public sealed record PaymentRefundStatusRequest(
    long RefundId,
    string ProviderReference,
    int ExpectedReversedAmountTetri,
    int PaymentAmountTetri);

public sealed record PaymentRefundResult(RefundStatus Status, string? ProviderReference);

public sealed record PaymentGatewayStatus(
    string ProviderReference,
    PaymentStatus Status,
    int AmountTetri,
    string Currency,
    int ReversedAmountTetri);
