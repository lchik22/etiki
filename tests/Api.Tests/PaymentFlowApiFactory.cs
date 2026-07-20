using System.Collections.Concurrent;
using System.Text.Json;
using Api.Domain;
using Api.Modules.Payments;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace Api.Tests;

public sealed class PaymentFlowApiFactory : PostgresApiFactory
{
    public RecordingPaymentGateway Gateway { get; } = new();

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        base.ConfigureWebHost(builder);
        builder.UseSetting("Outbox:MaxAttempts", "2");
        builder.UseSetting("Outbox:AlertAfterAttempts", "1");
        builder.UseSetting("Outbox:RetryBaseDelaySeconds", "1");
        builder.ConfigureTestServices(services =>
        {
            services.RemoveAll<IPaymentGateway>();
            services.AddSingleton<IPaymentGateway>(Gateway);
        });
    }
}

public sealed class RecordingPaymentGateway : IPaymentGateway
{
    private readonly ConcurrentDictionary<long, PaymentRefundResult> _refunds = new();
    private int _captureCalls;
    private int _refundCalls;

    public string Provider => PaymentProviderNames.Fake;

    public bool FailCapture { get; set; }

    public int CaptureCalls => Volatile.Read(ref _captureCalls);

    public int RefundCalls => Volatile.Read(ref _refundCalls);

    public void Reset()
    {
        FailCapture = false;
        Interlocked.Exchange(ref _captureCalls, 0);
        Interlocked.Exchange(ref _refundCalls, 0);
        _refunds.Clear();
    }

    public Task<PaymentCheckoutSession> CreateAsync(
        CreatePaymentGatewayRequest request,
        CancellationToken cancellationToken = default) =>
        Task.FromResult(new PaymentCheckoutSession(
            new Uri($"/api/v1/payments/fake/checkout/{request.PaymentId}", UriKind.Relative),
            $"fake-p{request.PaymentId}"));

    public Task<PaymentCallbackResolution> ResolveCallbackAsync(
        string rawPayload,
        CancellationToken cancellationToken = default)
    {
        var callback = JsonSerializer.Deserialize<FakeCallback>(rawPayload, JsonSerializerOptions.Web)
            ?? throw new PaymentCallbackAuthenticationException("Fake callback is invalid.");
        return Task.FromResult(new PaymentCallbackResolution(
            $"fake-p{callback.PaymentId}",
            PaymentStatus.Authorized,
            callback.AmountTetri,
            "GEL"));
    }

    public Task<PaymentCaptureResult> CaptureAsync(
        CapturePaymentGatewayRequest request,
        CancellationToken cancellationToken = default)
    {
        Interlocked.Increment(ref _captureCalls);
        if (FailCapture)
        {
            throw new PaymentGatewayException("Configured capture failure.");
        }

        return Task.FromResult(new PaymentCaptureResult(PaymentStatus.Captured));
    }

    public Task<PaymentRefundResult> RefundAsync(
        RefundPaymentGatewayRequest request,
        CancellationToken cancellationToken = default)
    {
        if (_refunds.TryGetValue(request.RefundId, out var existing))
        {
            return Task.FromResult(existing);
        }

        Interlocked.Increment(ref _refundCalls);
        var result = new PaymentRefundResult(
            RefundStatus.Succeeded,
            $"fake-r{request.RefundId}");
        _refunds[request.RefundId] = result;
        return Task.FromResult(result);
    }

    private sealed record FakeCallback(long PaymentId, int AmountTetri);
}
