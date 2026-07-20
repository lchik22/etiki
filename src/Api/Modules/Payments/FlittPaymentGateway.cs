using System.Globalization;
using System.Net.Http.Json;
using System.Text.Json;
using Api.Domain;
using Microsoft.Extensions.Options;

namespace Api.Modules.Payments;

/// <summary>
/// Flitt hosted-checkout client for GEL card preauthorizations. Provider payloads
/// contain no traveler data; the deterministic order id is the only link back to
/// the platform's payment record.
/// </summary>
public sealed class FlittPaymentGateway(
    HttpClient httpClient,
    IOptions<FlittPaymentGatewayOptions> options) : IPaymentGateway
{
    public static readonly Uri ApiBaseAddress = new("https://pay.flitt.com/");

    private const string ProtocolVersion = "1.0.1";
    private const string Currency = "GEL";
    private const string CardPaymentSystem = "card";
    private const string OrderDescription = "ETIKI booking";
    private const int CheckoutLifetimeSeconds = 3_300;

    private readonly FlittPaymentGatewayOptions _options = options.Value;

    public string Provider => PaymentProviderNames.Flitt;

    public async Task<PaymentCheckoutSession> CreateAsync(
        CreatePaymentGatewayRequest request,
        CancellationToken cancellationToken = default)
    {
        ValidatePositive(request.PaymentId, nameof(request.PaymentId));
        ValidatePositive(request.AmountTetri, nameof(request.AmountTetri));
        ValidateHttpsUrl(request.ResponseUrl, nameof(request.ResponseUrl));
        ValidateHttpsUrl(request.CallbackUrl, nameof(request.CallbackUrl));

        var providerReference = ProviderReference(request.PaymentId);
        var parameters = BaseParameters(providerReference);
        parameters["order_desc"] = OrderDescription;
        parameters["amount"] = request.AmountTetri;
        parameters["currency"] = Currency;
        parameters["response_url"] = request.ResponseUrl.AbsoluteUri;
        parameters["server_callback_url"] = request.CallbackUrl.AbsoluteUri;
        parameters["lifetime"] = CheckoutLifetimeSeconds;
        parameters["preauth"] = "Y";
        parameters["delayed"] = "Y";
        // Delayed capture is supported only by card payments.
        parameters["payment_systems"] = CardPaymentSystem;
        Sign(parameters);

        var response = await PostAsync(
            "api/checkout/url",
            parameters,
            "checkout creation",
            cancellationToken);
        EnsureRequestSucceeded(response, "checkout creation");
        VerifySignatureWhenPresent(response, "checkout creation");

        var checkoutUrlValue = RequiredScalar(response, "checkout_url", "checkout creation");
        if (!Uri.TryCreate(checkoutUrlValue, UriKind.Absolute, out var checkoutUrl)
            || checkoutUrl.Scheme != Uri.UriSchemeHttps
            || !string.Equals(checkoutUrl.Host, ApiBaseAddress.Host, StringComparison.OrdinalIgnoreCase))
        {
            throw new PaymentGatewayException("Flitt checkout creation returned an unsafe redirect URL.");
        }

        return new PaymentCheckoutSession(checkoutUrl, providerReference);
    }

    public async Task<PaymentCallbackResolution> ResolveCallbackAsync(
        string rawPayload,
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(rawPayload))
        {
            throw new PaymentCallbackAuthenticationException("Flitt callback body is empty.");
        }

        JsonElement callback;
        try
        {
            using var document = JsonDocument.Parse(rawPayload);
            callback = document.RootElement.Clone();
        }
        catch (JsonException exception)
        {
            throw new PaymentCallbackAuthenticationException(
                "Flitt callback body is not valid JSON.",
                exception);
        }

        if (callback.ValueKind != JsonValueKind.Object
            || !FlittSignature.Verify(_options.PaymentSecret, callback))
        {
            throw new PaymentCallbackAuthenticationException("Flitt callback signature is invalid.");
        }

        EnsureMerchant(callback, "callback", authenticationFailure: true);
        var providerReference = Scalar(callback, "order_id");
        if (providerReference is null)
        {
            throw new PaymentCallbackAuthenticationException("Flitt callback order id is missing.");
        }
        if (!IsProviderReference(providerReference))
        {
            throw new PaymentCallbackAuthenticationException("Flitt callback order id is not recognized.");
        }

        return await ResolveStatusAsync(providerReference, cancellationToken);
    }

    public async Task<PaymentCaptureResult> CaptureAsync(
        CapturePaymentGatewayRequest request,
        CancellationToken cancellationToken = default)
    {
        ValidateProviderReference(request.ProviderReference);
        ValidatePositive(request.AmountTetri, nameof(request.AmountTetri));

        var parameters = BaseParameters(request.ProviderReference);
        parameters["amount"] = request.AmountTetri;
        parameters["currency"] = Currency;
        Sign(parameters);

        var response = await PostAsync(
            "api/capture/order_id",
            parameters,
            "capture",
            cancellationToken);
        EnsureRequestSucceeded(response, "capture");
        VerifySignatureWhenPresent(response, "capture");
        EnsureResponseIdentity(response, request.ProviderReference, "capture");

        return Scalar(response, "capture_status") switch
        {
            "captured" => new PaymentCaptureResult(PaymentStatus.Captured),
            "hold" => throw new PaymentGatewayException("Flitt capture is still pending."),
            _ => throw new PaymentGatewayException("Flitt capture returned an unknown status."),
        };
    }

    public async Task<PaymentRefundResult> RefundAsync(
        RefundPaymentGatewayRequest request,
        CancellationToken cancellationToken = default)
    {
        ValidateProviderReference(request.ProviderReference);
        ValidatePositive(request.RefundId, nameof(request.RefundId));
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

        var reverseId = request.RefundId.ToString(CultureInfo.InvariantCulture);
        var parameters = BaseParameters(request.ProviderReference);
        parameters["amount"] = request.AmountTetri;
        parameters["currency"] = Currency;
        parameters["reverse_id"] = reverseId;
        Sign(parameters);

        var response = await PostAsync(
            "api/reverse/order_id",
            parameters,
            "reversal",
            cancellationToken);
        EnsureRequestSucceeded(response, "reversal");
        RequireValidSignature(response, "reversal");
        EnsureResponseIdentity(response, request.ProviderReference, "reversal");

        var returnedReverseId = Scalar(response, "reverse_id");
        if (!string.IsNullOrEmpty(returnedReverseId) && returnedReverseId != reverseId)
        {
            throw new PaymentGatewayException("Flitt reversal returned a mismatched idempotency reference.");
        }

        var status = Scalar(response, "reverse_status") switch
        {
            "approved" or "reversed" => RefundStatus.Succeeded,
            "created" or "processing" => RefundStatus.Initiated,
            "declined" or "expired" => RefundStatus.Failed,
            _ => throw new PaymentGatewayException("Flitt reversal returned an unknown status."),
        };
        var providerReference = Scalar(response, "transaction_id")
            ?? returnedReverseId
            ?? reverseId;
        return new PaymentRefundResult(status, providerReference);
    }

    public async Task<PaymentRefundResult> GetRefundStatusAsync(
        PaymentRefundStatusRequest request,
        CancellationToken cancellationToken = default)
    {
        ValidateProviderReference(request.ProviderReference);
        ValidatePositive(request.RefundId, nameof(request.RefundId));
        ValidatePositive(request.ExpectedReversedAmountTetri, nameof(request.ExpectedReversedAmountTetri));
        ValidatePositive(request.PaymentAmountTetri, nameof(request.PaymentAmountTetri));
        if (request.ExpectedReversedAmountTetri > request.PaymentAmountTetri)
        {
            throw new ArgumentOutOfRangeException(
                nameof(request.ExpectedReversedAmountTetri),
                "Expected reversed amount cannot exceed the payment amount.");
        }

        var response = await GetStatusResponseAsync(request.ProviderReference, cancellationToken);
        var actualAmount = RequiredPositiveInt(response, "actual_amount", "refund status lookup");
        var actualCurrency = RequiredScalar(response, "actual_currency", "refund status lookup");
        var reversedAmount = RequiredNonNegativeInt(response, "reversal_amount", "refund status lookup");
        if (actualAmount != request.PaymentAmountTetri
            || actualCurrency != Currency
            || reversedAmount > actualAmount)
        {
            throw new PaymentGatewayException(
                "Flitt refund status lookup does not match the GEL payment being reversed.");
        }

        return reversedAmount >= request.ExpectedReversedAmountTetri
            ? new PaymentRefundResult(
                RefundStatus.Succeeded,
                request.RefundId.ToString(CultureInfo.InvariantCulture))
            : new PaymentRefundResult(RefundStatus.Initiated, null);
    }

    public async Task<PaymentGatewayStatus> GetStatusAsync(
        string providerReference,
        CancellationToken cancellationToken = default)
    {
        ValidateProviderReference(providerReference);
        var response = await GetStatusResponseAsync(providerReference, cancellationToken);

        var amountTetri = RequiredPositiveInt(response, "amount", "status lookup");
        var currency = RequiredScalar(response, "currency", "status lookup");
        if (currency != Currency)
        {
            throw new PaymentGatewayException("Flitt status lookup returned an unexpected currency.");
        }

        var captureStatus = CaptureStatus(response);
        var status = Scalar(response, "order_status") switch
        {
            "created" or "processing" => PaymentStatus.Pending,
            "approved" when captureStatus == "captured" => PaymentStatus.Captured,
            "approved" when captureStatus is null or "hold" => PaymentStatus.Authorized,
            "approved" => throw new PaymentGatewayException(
                "Flitt status lookup returned an unknown capture status."),
            "expired" or "declined" => PaymentStatus.Failed,
            "reversed" => PaymentStatus.Voided,
            _ => throw new PaymentGatewayException("Flitt status lookup returned an unknown order status."),
        };

        if (status is PaymentStatus.Authorized or PaymentStatus.Captured)
        {
            var actualAmount = RequiredPositiveInt(response, "actual_amount", "status lookup");
            var actualCurrency = RequiredScalar(response, "actual_currency", "status lookup");
            var paymentSystem = RequiredScalar(response, "payment_system", "status lookup");
            if (actualAmount != amountTetri
                || actualCurrency != Currency
                || paymentSystem != CardPaymentSystem)
            {
                throw new PaymentGatewayException(
                    "Flitt approved order does not match the GEL card preauthorization workflow.");
            }
        }

        var reversedAmountTetri = RequiredNonNegativeInt(
            response,
            "reversal_amount",
            "status lookup");
        if (reversedAmountTetri > amountTetri)
        {
            throw new PaymentGatewayException(
                "Flitt status lookup returned a reversal amount above the order amount.");
        }

        return new PaymentGatewayStatus(
            providerReference,
            status,
            amountTetri,
            currency,
            reversedAmountTetri);
    }

    private async Task<PaymentCallbackResolution> ResolveStatusAsync(
        string providerReference,
        CancellationToken cancellationToken)
    {
        var status = await GetStatusAsync(providerReference, cancellationToken);
        return new PaymentCallbackResolution(
            status.ProviderReference,
            status.Status,
            status.AmountTetri,
            status.Currency);
    }

    private async Task<JsonElement> GetStatusResponseAsync(
        string providerReference,
        CancellationToken cancellationToken)
    {
        var parameters = BaseParameters(providerReference);
        Sign(parameters);

        var response = await PostAsync(
            "api/status/order_id",
            parameters,
            "status lookup",
            cancellationToken);
        if (Scalar(response, "response_status") != "success"
            && Scalar(response, "error_code") == "1018")
        {
            throw new PaymentGatewayOrderNotFoundException(providerReference);
        }
        EnsureRequestSucceeded(response, "status lookup");
        RequireValidSignature(response, "status lookup");
        EnsureResponseIdentity(response, providerReference, "status lookup");
        return response;
    }

    private Dictionary<string, object?> BaseParameters(string providerReference) => new(StringComparer.Ordinal)
    {
        ["version"] = ProtocolVersion,
        ["order_id"] = providerReference,
        ["merchant_id"] = _options.MerchantId,
    };

    private void Sign(Dictionary<string, object?> parameters) =>
        parameters["signature"] = FlittSignature.Generate(_options.PaymentSecret, parameters);

    private async Task<JsonElement> PostAsync(
        string path,
        Dictionary<string, object?> parameters,
        string operation,
        CancellationToken cancellationToken)
    {
        HttpResponseMessage response;
        try
        {
            response = await httpClient.PostAsJsonAsync(
                path,
                new Dictionary<string, object?> { ["request"] = parameters },
                cancellationToken);
        }
        catch (Exception exception) when (
            exception is HttpRequestException
            || exception is TaskCanceledException && !cancellationToken.IsCancellationRequested)
        {
            throw new PaymentGatewayException($"Flitt {operation} request failed.", exception);
        }

        using (response)
        {
            var body = await response.Content.ReadAsStringAsync(cancellationToken);
            if (!response.IsSuccessStatusCode)
            {
                throw new PaymentGatewayException(
                    $"Flitt {operation} returned HTTP {(int)response.StatusCode}.");
            }

            try
            {
                using var document = JsonDocument.Parse(body);
                if (document.RootElement.ValueKind != JsonValueKind.Object
                    || !document.RootElement.TryGetProperty("response", out var responseBody)
                    || responseBody.ValueKind != JsonValueKind.Object)
                {
                    throw new PaymentGatewayException($"Flitt {operation} returned an invalid response envelope.");
                }

                return responseBody.Clone();
            }
            catch (JsonException exception)
            {
                throw new PaymentGatewayException(
                    $"Flitt {operation} returned invalid JSON.",
                    exception);
            }
        }
    }

    private static void EnsureRequestSucceeded(JsonElement response, string operation)
    {
        if (Scalar(response, "response_status") == "success")
        {
            return;
        }

        var errorCode = Scalar(response, "error_code");
        var safeCode = int.TryParse(errorCode, NumberStyles.None, CultureInfo.InvariantCulture, out var parsed)
            ? $" with code {parsed}"
            : string.Empty;
        throw new PaymentGatewayException($"Flitt {operation} failed{safeCode}.");
    }

    private void EnsureResponseIdentity(
        JsonElement response,
        string providerReference,
        string operation)
    {
        EnsureMerchant(response, operation, authenticationFailure: false);
        if (RequiredScalar(response, "order_id", operation) != providerReference)
        {
            throw new PaymentGatewayException($"Flitt {operation} returned a mismatched order id.");
        }
    }

    private void EnsureMerchant(JsonElement response, string operation, bool authenticationFailure)
    {
        var merchantId = Scalar(response, "merchant_id");
        if (long.TryParse(merchantId, NumberStyles.None, CultureInfo.InvariantCulture, out var parsed)
            && parsed == _options.MerchantId)
        {
            return;
        }

        if (authenticationFailure)
        {
            throw new PaymentCallbackAuthenticationException("Flitt callback merchant id is invalid.");
        }

        throw new PaymentGatewayException($"Flitt {operation} returned a mismatched merchant id.");
    }

    private void RequireValidSignature(JsonElement response, string operation)
    {
        if (!FlittSignature.Verify(_options.PaymentSecret, response))
        {
            throw new PaymentGatewayException($"Flitt {operation} response signature is invalid.");
        }
    }

    private void VerifySignatureWhenPresent(JsonElement response, string operation)
    {
        if (response.TryGetProperty("signature", out _))
        {
            RequireValidSignature(response, operation);
        }
    }

    private static string RequiredScalar(JsonElement element, string name, string operation) =>
        Scalar(element, name)
        ?? throw new PaymentGatewayException($"Flitt {operation} response is missing {name}.");

    private static string? Scalar(JsonElement element, string name)
    {
        if (!element.TryGetProperty(name, out var value))
        {
            return null;
        }

        return value.ValueKind switch
        {
            JsonValueKind.String => string.IsNullOrEmpty(value.GetString()) ? null : value.GetString(),
            JsonValueKind.Number => value.GetRawText(),
            _ => null,
        };
    }

    private static int RequiredPositiveInt(JsonElement element, string name, string operation)
    {
        var value = RequiredScalar(element, name, operation);
        if (!int.TryParse(value, NumberStyles.None, CultureInfo.InvariantCulture, out var parsed)
            || parsed <= 0)
        {
            throw new PaymentGatewayException($"Flitt {operation} returned an invalid {name}.");
        }

        return parsed;
    }

    private static int RequiredNonNegativeInt(JsonElement element, string name, string operation)
    {
        var value = RequiredScalar(element, name, operation);
        if (!int.TryParse(value, NumberStyles.None, CultureInfo.InvariantCulture, out var parsed)
            || parsed < 0)
        {
            throw new PaymentGatewayException($"Flitt {operation} returned an invalid {name}.");
        }

        return parsed;
    }

    private static string? CaptureStatus(JsonElement response)
    {
        var additionalInfo = Scalar(response, "additional_info");
        if (additionalInfo is null)
        {
            return null;
        }

        try
        {
            using var document = JsonDocument.Parse(additionalInfo);
            if (document.RootElement.ValueKind != JsonValueKind.Object
                || !document.RootElement.TryGetProperty("capture_status", out var value)
                || value.ValueKind == JsonValueKind.Null)
            {
                return null;
            }

            return value.ValueKind == JsonValueKind.String
                && !string.IsNullOrWhiteSpace(value.GetString())
                    ? value.GetString()
                    : throw new PaymentGatewayException(
                        "Flitt status lookup returned an invalid capture status.");
        }
        catch (JsonException exception)
        {
            throw new PaymentGatewayException(
                "Flitt status lookup returned invalid additional information.",
                exception);
        }
    }

    private static string ProviderReference(long paymentId) => $"etiki-p{paymentId}";

    private static bool IsProviderReference(string providerReference) =>
        providerReference.StartsWith("etiki-p", StringComparison.Ordinal)
        && long.TryParse(
            providerReference.AsSpan("etiki-p".Length),
            NumberStyles.None,
            CultureInfo.InvariantCulture,
            out var paymentId)
        && paymentId > 0
        && providerReference == ProviderReference(paymentId);

    private static void ValidateProviderReference(string providerReference)
    {
        if (!IsProviderReference(providerReference))
        {
            throw new ArgumentException("Flitt provider reference is invalid.", nameof(providerReference));
        }
    }

    private static void ValidatePositive(long value, string parameterName)
    {
        if (value <= 0)
        {
            throw new ArgumentOutOfRangeException(parameterName, "Value must be positive.");
        }
    }

    private static void ValidateHttpsUrl(Uri value, string parameterName)
    {
        if (!value.IsAbsoluteUri || value.Scheme != Uri.UriSchemeHttps)
        {
            throw new ArgumentException("Flitt callback and response URLs must use HTTPS.", parameterName);
        }
    }
}
