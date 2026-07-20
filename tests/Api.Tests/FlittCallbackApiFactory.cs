using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Api.Modules.Payments;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Options;

namespace Api.Tests;

public sealed class FlittCallbackApiFactory : PostgresApiFactory
{
    public const int MerchantId = 1549901;
    public const string PaymentSecret = "sandbox-payment-secret";

    public FlittStatusHandler Flitt { get; } = new();

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        base.ConfigureWebHost(builder);
        builder.UseSetting("Payments:Provider", PaymentProviderNames.Flitt);
        builder.UseSetting("Payments:Flitt:MerchantId", MerchantId.ToString());
        builder.UseSetting("Payments:Flitt:PaymentSecret", PaymentSecret);
        builder.ConfigureTestServices(services =>
        {
            services.RemoveAll<IPaymentGateway>();
            services.AddSingleton<IPaymentGateway>(new FlittPaymentGateway(
                new HttpClient(Flitt) { BaseAddress = FlittPaymentGateway.ApiBaseAddress },
                Options.Create(new FlittPaymentGatewayOptions
                {
                    MerchantId = MerchantId,
                    PaymentSecret = PaymentSecret,
                })));
        });
    }
}

public sealed class FlittStatusHandler : HttpMessageHandler
{
    private int _calls;
    private string _orderStatus = "approved";
    private int _amountTetri = 12_500;
    private string _currency = "GEL";
    private int? _apiErrorCode;

    public int Calls => Volatile.Read(ref _calls);

    public void Reset(
        string orderStatus = "approved",
        int amountTetri = 12_500,
        string currency = "GEL",
        int? apiErrorCode = null)
    {
        _orderStatus = orderStatus;
        _amountTetri = amountTetri;
        _currency = currency;
        _apiErrorCode = apiErrorCode;
        Interlocked.Exchange(ref _calls, 0);
    }

    protected override async Task<HttpResponseMessage> SendAsync(
        HttpRequestMessage request,
        CancellationToken cancellationToken)
    {
        Interlocked.Increment(ref _calls);
        if (request.RequestUri?.AbsolutePath != "/api/status/order_id")
        {
            throw new InvalidOperationException("The callback resolver called an unexpected Flitt endpoint.");
        }

        using var body = JsonDocument.Parse(
            await request.Content!.ReadAsStringAsync(cancellationToken));
        var parameters = body.RootElement.GetProperty("request");
        if (!FlittSignature.Verify(FlittCallbackApiFactory.PaymentSecret, parameters))
        {
            throw new InvalidOperationException("The callback resolver sent an invalid status signature.");
        }

        var orderId = parameters.GetProperty("order_id").GetString()
            ?? throw new InvalidOperationException("The callback resolver omitted the order id.");
        if (_apiErrorCode is { } errorCode)
        {
            return new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = JsonContent.Create(new
                {
                    response = new
                    {
                        response_status = "failure",
                        error_code = errorCode,
                    },
                }),
            };
        }

        var response = new Dictionary<string, object?>
        {
            ["response_status"] = "success",
            ["order_status"] = _orderStatus,
            ["order_id"] = orderId,
            ["merchant_id"] = FlittCallbackApiFactory.MerchantId,
            ["amount"] = _amountTetri.ToString(System.Globalization.CultureInfo.InvariantCulture),
            ["currency"] = _currency,
            ["reversal_amount"] = "0",
        };
        if (_orderStatus == "approved")
        {
            response["actual_amount"] = _amountTetri.ToString(
                System.Globalization.CultureInfo.InvariantCulture);
            response["actual_currency"] = _currency;
            response["payment_system"] = "card";
        }
        response["signature"] = FlittSignature.Generate(
            FlittCallbackApiFactory.PaymentSecret,
            response);

        return new HttpResponseMessage(HttpStatusCode.OK)
        {
            Content = JsonContent.Create(new Dictionary<string, object?>
            {
                ["response"] = response,
            }),
        };
    }
}
