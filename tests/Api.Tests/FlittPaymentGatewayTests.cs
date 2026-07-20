using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Api.Domain;
using Api.Modules.Payments;
using FluentAssertions;
using Microsoft.Extensions.Options;

namespace Api.Tests;

public sealed class FlittPaymentGatewayTests
{
    private const string PaymentSecret = "sandbox-payment-secret";
    private const int MerchantId = 1549901;

    [Fact]
    public async Task CreateAsync_ShouldSendCardOnlyPreauthorizationWithoutTravelerData()
    {
        var handler = new StubHttpMessageHandler(async (request, cancellationToken) =>
        {
            request.RequestUri!.AbsolutePath.Should().Be("/api/checkout/url");
            using var body = await ReadBodyAsync(request, cancellationToken);
            var parameters = body.RootElement.GetProperty("request");
            parameters.GetProperty("version").GetString().Should().Be("1.0.1");
            parameters.GetProperty("order_id").GetString().Should().Be("etiki-p42");
            parameters.GetProperty("merchant_id").GetInt32().Should().Be(MerchantId);
            parameters.GetProperty("order_desc").GetString().Should().Be("ETIKI booking");
            parameters.GetProperty("amount").GetInt32().Should().Be(12_500);
            parameters.GetProperty("currency").GetString().Should().Be("GEL");
            parameters.GetProperty("response_url").GetString()
                .Should().Be("https://example.test/payment/result");
            parameters.GetProperty("server_callback_url").GetString()
                .Should().Be("https://example.test/api/v1/payments/callback");
            parameters.GetProperty("lifetime").GetInt32().Should().Be(3_300);
            parameters.GetProperty("preauth").GetString().Should().Be("Y");
            parameters.GetProperty("delayed").GetString().Should().Be("Y");
            parameters.GetProperty("payment_systems").GetString().Should().Be("card");
            parameters.TryGetProperty("sender_email", out _).Should().BeFalse();
            parameters.TryGetProperty("merchant_data", out _).Should().BeFalse();
            FlittSignature.Verify(PaymentSecret, parameters).Should().BeTrue();

            return ApiResponse(new Dictionary<string, object?>
            {
                ["response_status"] = "success",
                ["checkout_url"] = "https://pay.flitt.com/merchants/test/checkout?token=sandbox",
            }, sign: false);
        });
        var gateway = CreateGateway(handler);

        var result = await gateway.CreateAsync(new CreatePaymentGatewayRequest(
            42,
            12_500,
            new Uri("https://example.test/payment/result"),
            new Uri("https://example.test/api/v1/payments/callback")));

        result.Should().Be(new PaymentCheckoutSession(
            new Uri("https://pay.flitt.com/merchants/test/checkout?token=sandbox"),
            "etiki-p42"));
    }

    [Fact]
    public async Task CreateAsync_ShouldRejectCheckoutUrlOutsideFlitt()
    {
        var handler = new StubHttpMessageHandler((_, _) => Task.FromResult(ApiResponse(
            new Dictionary<string, object?>
            {
                ["response_status"] = "success",
                ["checkout_url"] = "https://attacker.example/checkout",
            },
            sign: false)));
        var gateway = CreateGateway(handler);

        var act = () => gateway.CreateAsync(new CreatePaymentGatewayRequest(
            42,
            12_500,
            new Uri("https://example.test/payment/result"),
            new Uri("https://example.test/api/v1/payments/callback")));

        await act.Should().ThrowAsync<PaymentGatewayException>()
            .WithMessage("*unsafe redirect URL*");
    }

    [Fact]
    public async Task ResolveCallbackAsync_ShouldRejectInvalidSignature_WithoutStatusLookup()
    {
        var handler = new StubHttpMessageHandler((_, _) => throw new InvalidOperationException(
            "An unauthenticated callback must not trigger a provider request."));
        var gateway = CreateGateway(handler);
        var callback = Callback("approved");
        callback["signature"] = "0000000000000000000000000000000000000000";

        var act = () => gateway.ResolveCallbackAsync(JsonSerializer.Serialize(callback));

        await act.Should().ThrowAsync<PaymentCallbackAuthenticationException>();
        handler.Calls.Should().Be(0);
    }

    [Fact]
    public async Task ResolveCallbackAsync_ShouldRejectMismatchedMerchant_WithoutStatusLookup()
    {
        var handler = new StubHttpMessageHandler((_, _) => throw new InvalidOperationException(
            "A callback for another merchant must not trigger a provider request."));
        var gateway = CreateGateway(handler);
        var callback = Callback("approved");
        callback["merchant_id"] = MerchantId + 1;
        callback["signature"] = FlittSignature.Generate(PaymentSecret, callback);

        var act = () => gateway.ResolveCallbackAsync(JsonSerializer.Serialize(callback));

        await act.Should().ThrowAsync<PaymentCallbackAuthenticationException>()
            .WithMessage("*merchant id is invalid*");
        handler.Calls.Should().Be(0);
    }

    [Fact]
    public async Task ResolveCallbackAsync_ShouldUseStatusLookupInsteadOfCallbackClaim()
    {
        var handler = StatusHandler("declined");
        var gateway = CreateGateway(handler);

        var result = await gateway.ResolveCallbackAsync(SignedCallback("approved"));

        result.Should().Be(new PaymentCallbackResolution("etiki-p42", PaymentStatus.Failed, 12_500, "GEL"));
        handler.Calls.Should().Be(1);
    }

    [Theory]
    [InlineData("created", PaymentStatus.Pending)]
    [InlineData("processing", PaymentStatus.Pending)]
    [InlineData("approved", PaymentStatus.Authorized)]
    [InlineData("expired", PaymentStatus.Failed)]
    [InlineData("declined", PaymentStatus.Failed)]
    [InlineData("reversed", PaymentStatus.Voided)]
    public async Task ResolveCallbackAsync_ShouldMapAuthoritativeOrderStatus(
        string orderStatus,
        PaymentStatus expectedStatus)
    {
        var gateway = CreateGateway(StatusHandler(orderStatus));

        var result = await gateway.ResolveCallbackAsync(SignedCallback("processing"));

        result.Should().Be(new PaymentCallbackResolution("etiki-p42", expectedStatus, 12_500, "GEL"));
    }

    [Fact]
    public async Task GetStatusAsync_ShouldReadCaptureAndCumulativeReversalState()
    {
        var response = StatusResponse("approved");
        response["additional_info"] =
            """{"capture_status":"captured","capture_amount":12500}""";
        response["reversal_amount"] = "6250";
        var gateway = CreateGateway(new StubHttpMessageHandler((_, _) =>
            Task.FromResult(ApiResponse(response))));

        var result = await gateway.GetStatusAsync("etiki-p42");

        result.Should().Be(new PaymentGatewayStatus(
            "etiki-p42",
            PaymentStatus.Captured,
            12_500,
            "GEL",
            6_250));
    }

    [Fact]
    public async Task ResolveCallbackAsync_ShouldRejectUnsignedStatusResponse()
    {
        var handler = new StubHttpMessageHandler((_, _) => Task.FromResult(ApiResponse(
            StatusResponse("approved"),
            sign: false)));
        var gateway = CreateGateway(handler);

        var act = () => gateway.ResolveCallbackAsync(SignedCallback("approved"));

        await act.Should().ThrowAsync<PaymentGatewayException>()
            .WithMessage("*status lookup response signature is invalid*");
    }

    [Theory]
    [InlineData("wallet", 12_500, "GEL")]
    [InlineData("card", 12_499, "GEL")]
    [InlineData("card", 12_500, "USD")]
    public async Task ResolveCallbackAsync_ShouldRejectApprovedOrderOutsideChosenWorkflow(
        string paymentSystem,
        int actualAmount,
        string actualCurrency)
    {
        var status = StatusResponse("approved");
        status["payment_system"] = paymentSystem;
        status["actual_amount"] = actualAmount;
        status["actual_currency"] = actualCurrency;
        var handler = new StubHttpMessageHandler((_, _) => Task.FromResult(ApiResponse(status)));
        var gateway = CreateGateway(handler);

        var act = () => gateway.ResolveCallbackAsync(SignedCallback("approved"));

        await act.Should().ThrowAsync<PaymentGatewayException>()
            .WithMessage("*does not match the GEL card preauthorization workflow*");
    }

    [Fact]
    public async Task CaptureAsync_ShouldSendSignedFullCaptureAndRequireCapturedStatus()
    {
        var handler = new StubHttpMessageHandler(async (request, cancellationToken) =>
        {
            request.RequestUri!.AbsolutePath.Should().Be("/api/capture/order_id");
            using var body = await ReadBodyAsync(request, cancellationToken);
            var parameters = body.RootElement.GetProperty("request");
            parameters.GetProperty("order_id").GetString().Should().Be("etiki-p42");
            parameters.GetProperty("amount").GetInt32().Should().Be(12_500);
            parameters.GetProperty("currency").GetString().Should().Be("GEL");
            FlittSignature.Verify(PaymentSecret, parameters).Should().BeTrue();

            return ApiResponse(new Dictionary<string, object?>
            {
                ["response_status"] = "success",
                ["capture_status"] = "captured",
                ["order_id"] = "etiki-p42",
                ["merchant_id"] = MerchantId,
            }, sign: false);
        });
        var gateway = CreateGateway(handler);

        var result = await gateway.CaptureAsync(new CapturePaymentGatewayRequest("etiki-p42", 12_500));

        result.Status.Should().Be(PaymentStatus.Captured);
    }

    [Fact]
    public async Task CaptureAsync_ShouldFailForPendingHold()
    {
        var handler = new StubHttpMessageHandler((_, _) => Task.FromResult(ApiResponse(
            new Dictionary<string, object?>
            {
                ["response_status"] = "success",
                ["capture_status"] = "hold",
                ["order_id"] = "etiki-p42",
                ["merchant_id"] = MerchantId,
            },
            sign: false)));
        var gateway = CreateGateway(handler);

        var act = () => gateway.CaptureAsync(new CapturePaymentGatewayRequest("etiki-p42", 12_500));

        await act.Should().ThrowAsync<PaymentGatewayException>().WithMessage("*still pending*");
    }

    [Fact]
    public async Task RefundAsync_ShouldSendStableReverseIdAndReturnTransactionReference()
    {
        var handler = new StubHttpMessageHandler(async (request, cancellationToken) =>
        {
            request.RequestUri!.AbsolutePath.Should().Be("/api/reverse/order_id");
            using var body = await ReadBodyAsync(request, cancellationToken);
            var parameters = body.RootElement.GetProperty("request");
            parameters.GetProperty("order_id").GetString().Should().Be("etiki-p42");
            parameters.GetProperty("amount").GetInt32().Should().Be(6_250);
            parameters.GetProperty("currency").GetString().Should().Be("GEL");
            parameters.GetProperty("reverse_id").GetString().Should().Be("7");
            parameters.TryGetProperty("email", out _).Should().BeFalse();
            parameters.TryGetProperty("comment", out _).Should().BeFalse();
            FlittSignature.Verify(PaymentSecret, parameters).Should().BeTrue();

            return ApiResponse(new Dictionary<string, object?>
            {
                ["response_status"] = "success",
                ["reverse_status"] = "approved",
                ["order_id"] = "etiki-p42",
                ["merchant_id"] = MerchantId,
                ["reverse_id"] = "7",
                ["transaction_id"] = "sandbox-transaction-1",
            });
        });
        var gateway = CreateGateway(handler);

        var result = await gateway.RefundAsync(new RefundPaymentGatewayRequest(
            7,
            "etiki-p42",
            6_250,
            12_500,
            PaymentStatus.Captured));

        result.Should().Be(new PaymentRefundResult(RefundStatus.Succeeded, "sandbox-transaction-1"));
    }

    [Fact]
    public async Task RefundAsync_ShouldRejectPartialReverseOfAuthorization_WithoutProviderCall()
    {
        var handler = new StubHttpMessageHandler((_, _) => throw new InvalidOperationException(
            "An invalid partial void must not call Flitt."));
        var gateway = CreateGateway(handler);

        var act = () => gateway.RefundAsync(new RefundPaymentGatewayRequest(
            7,
            "etiki-p42",
            6_250,
            12_500,
            PaymentStatus.Authorized));

        await act.Should().ThrowAsync<ArgumentException>().WithMessage("*only be reversed in full*");
        handler.Calls.Should().Be(0);
    }

    [Theory]
    [InlineData(6_250, RefundStatus.Succeeded, "7")]
    [InlineData(5_000, RefundStatus.Initiated, null)]
    public async Task GetRefundStatusAsync_ShouldUseCumulativeReversalAmount(
        int reversalAmount,
        RefundStatus expectedStatus,
        string? expectedReference)
    {
        var handler = new StubHttpMessageHandler(async (request, cancellationToken) =>
        {
            request.RequestUri!.AbsolutePath.Should().Be("/api/status/order_id");
            using var body = await ReadBodyAsync(request, cancellationToken);
            var parameters = body.RootElement.GetProperty("request");
            parameters.GetProperty("order_id").GetString().Should().Be("etiki-p42");
            FlittSignature.Verify(PaymentSecret, parameters).Should().BeTrue();

            return ApiResponse(new Dictionary<string, object?>
            {
                ["response_status"] = "success",
                ["order_status"] = "approved",
                ["order_id"] = "etiki-p42",
                ["merchant_id"] = MerchantId,
                ["amount"] = "12500",
                ["currency"] = "GEL",
                ["actual_amount"] = "12500",
                ["actual_currency"] = "GEL",
                ["reversal_amount"] = reversalAmount.ToString(),
            });
        });
        var gateway = CreateGateway(handler);

        var result = await gateway.GetRefundStatusAsync(new PaymentRefundStatusRequest(
            7,
            "etiki-p42",
            6_250,
            12_500));

        result.Should().Be(new PaymentRefundResult(expectedStatus, expectedReference));
        handler.Calls.Should().Be(1);
    }

    [Fact]
    public async Task CreateAsync_ShouldExposeOnlySafeProviderErrorCode()
    {
        var handler = new StubHttpMessageHandler((_, _) => Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
        {
            Content = JsonContent.Create(new
            {
                response = new
                {
                    response_status = "failure",
                    error_code = 1014,
                    error_message = $"Invalid signature: {PaymentSecret}",
                },
            }),
        }));
        var gateway = CreateGateway(handler);

        var act = () => gateway.CreateAsync(new CreatePaymentGatewayRequest(
            42,
            12_500,
            new Uri("https://example.test/payment/result"),
            new Uri("https://example.test/api/v1/payments/callback")));

        var exception = await act.Should().ThrowAsync<PaymentGatewayException>();
        exception.Which.Message.Should().Be("Flitt checkout creation failed with code 1014.");
        exception.Which.Message.Should().NotContain(PaymentSecret);
    }

    private static FlittPaymentGateway CreateGateway(HttpMessageHandler handler) => new(
        new HttpClient(handler) { BaseAddress = FlittPaymentGateway.ApiBaseAddress },
        Options.Create(new FlittPaymentGatewayOptions
        {
            MerchantId = MerchantId,
            PaymentSecret = PaymentSecret,
        }));

    private static StubHttpMessageHandler StatusHandler(string orderStatus) => new(async (request, cancellationToken) =>
    {
        request.RequestUri!.AbsolutePath.Should().Be("/api/status/order_id");
        using var body = await ReadBodyAsync(request, cancellationToken);
        var parameters = body.RootElement.GetProperty("request");
        parameters.GetProperty("order_id").GetString().Should().Be("etiki-p42");
        parameters.GetProperty("merchant_id").GetInt32().Should().Be(MerchantId);
        FlittSignature.Verify(PaymentSecret, parameters).Should().BeTrue();
        return ApiResponse(StatusResponse(orderStatus));
    });

    private static Dictionary<string, object?> StatusResponse(string orderStatus)
    {
        var response = new Dictionary<string, object?>
        {
            ["response_status"] = "success",
            ["order_status"] = orderStatus,
            ["order_id"] = "etiki-p42",
            ["merchant_id"] = MerchantId,
            ["amount"] = "12500",
            ["currency"] = "GEL",
            ["reversal_amount"] = "0",
        };
        if (orderStatus == "approved")
        {
            response["actual_amount"] = "12500";
            response["actual_currency"] = "GEL";
            response["payment_system"] = "card";
        }
        return response;
    }

    private static Dictionary<string, object?> Callback(string orderStatus) => new()
    {
        ["response_status"] = "success",
        ["order_status"] = orderStatus,
        ["order_id"] = "etiki-p42",
        ["merchant_id"] = MerchantId,
        ["amount"] = "12500",
        ["currency"] = "GEL",
    };

    private static string SignedCallback(string orderStatus)
    {
        var callback = Callback(orderStatus);
        callback["signature"] = FlittSignature.Generate(PaymentSecret, callback);
        return JsonSerializer.Serialize(callback);
    }

    private static HttpResponseMessage ApiResponse(
        Dictionary<string, object?> response,
        bool sign = true)
    {
        if (sign)
        {
            response["signature"] = FlittSignature.Generate(PaymentSecret, response);
        }
        return new HttpResponseMessage(HttpStatusCode.OK)
        {
            Content = JsonContent.Create(new Dictionary<string, object?> { ["response"] = response }),
        };
    }

    private static async Task<JsonDocument> ReadBodyAsync(
        HttpRequestMessage request,
        CancellationToken cancellationToken) =>
        JsonDocument.Parse(await request.Content!.ReadAsStringAsync(cancellationToken));

    private sealed class StubHttpMessageHandler(
        Func<HttpRequestMessage, CancellationToken, Task<HttpResponseMessage>> handler) : HttpMessageHandler
    {
        public int Calls { get; private set; }

        protected override Task<HttpResponseMessage> SendAsync(
            HttpRequestMessage request,
            CancellationToken cancellationToken)
        {
            Calls++;
            return handler(request, cancellationToken);
        }
    }
}
