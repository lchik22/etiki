using System.Text;
using System.Text.Json;
using Api.Domain;
using Api.Infrastructure;
using Microsoft.EntityFrameworkCore;

namespace Api.Modules.Payments;

public static class PaymentsEndpoints
{
    private const int MaxCallbackBodyBytes = 64 * 1024;
    private static readonly UTF8Encoding StrictUtf8 = new(
        encoderShouldEmitUTF8Identifier: false,
        throwOnInvalidBytes: true);

    public static IEndpointRouteBuilder MapPaymentsEndpoints(this IEndpointRouteBuilder app)
    {
        app.MapPost("/api/v1/payments/callback", HandleCallback);
        app.MapMethods(
            "/api/v1/payments/return",
            [HttpMethods.Get, HttpMethods.Post],
            HandleReturn);
        app.MapGet("/api/v1/payments/fake/checkout/{paymentId:long}", HandleFakeCheckout);

        // Refund administration and payout endpoints are added with their console flows.
        return app;
    }

    private static IResult HandleReturn(IConfiguration configuration) =>
        Results.Redirect(PaymentReturnUrl(configuration).AbsoluteUri);

    private static async Task<IResult> HandleFakeCheckout(
        long paymentId,
        IPaymentGateway gateway,
        AppDbContext db,
        PaymentCallbackIngressService callbacks,
        IConfiguration configuration,
        CancellationToken cancellationToken)
    {
        if (gateway.Provider != PaymentProviderNames.Fake)
        {
            return Results.NotFound();
        }

        var payment = await db.Payments
            .AsNoTracking()
            .SingleOrDefaultAsync(
                row => row.Id == paymentId && row.Provider == PaymentProviderNames.Fake,
                cancellationToken);
        if (payment is null)
        {
            return Results.NotFound();
        }

        if (payment.Status is PaymentStatus.Created or PaymentStatus.Pending)
        {
            var rawCallback = JsonSerializer.Serialize(
                new { paymentId = payment.Id, amountTetri = payment.AmountTetri });
            await callbacks.AcceptAsync(rawCallback, cancellationToken);
        }

        return Results.Redirect(PaymentReturnUrl(configuration).AbsoluteUri);
    }

    private static Uri PaymentReturnUrl(IConfiguration configuration)
    {
        var baseUrl = (configuration["App:PublicBaseUrl"] ?? "http://localhost:4200")
            .TrimEnd('/');
        if (!Uri.TryCreate(
                $"{baseUrl}/en/book?payment=processing",
                UriKind.Absolute,
                out var returnUrl)
            || returnUrl.Scheme is not ("http" or "https"))
        {
            throw new InvalidOperationException(
                "App:PublicBaseUrl must be an absolute HTTP or HTTPS URL.");
        }

        return returnUrl;
    }

    private static async Task<IResult> HandleCallback(
        HttpRequest request,
        PaymentCallbackIngressService callbacks,
        CancellationToken cancellationToken)
    {
        if (!request.HasJsonContentType())
        {
            return Results.StatusCode(StatusCodes.Status415UnsupportedMediaType);
        }

        string? rawPayload;
        try
        {
            rawPayload = await ReadRawBodyAsync(request.Body, cancellationToken);
        }
        catch (DecoderFallbackException)
        {
            return Results.BadRequest();
        }

        if (rawPayload is null)
        {
            return Results.StatusCode(StatusCodes.Status413PayloadTooLarge);
        }

        await callbacks.AcceptAsync(rawPayload, cancellationToken);
        return Results.Ok();
    }

    private static async Task<string?> ReadRawBodyAsync(
        Stream body,
        CancellationToken cancellationToken)
    {
        await using var buffer = new MemoryStream(MaxCallbackBodyBytes);
        var chunk = new byte[8 * 1024];
        while (true)
        {
            var read = await body.ReadAsync(chunk, cancellationToken);
            if (read == 0)
            {
                break;
            }
            if (buffer.Length + read > MaxCallbackBodyBytes)
            {
                return null;
            }

            await buffer.WriteAsync(chunk.AsMemory(0, read), cancellationToken);
        }

        return StrictUtf8.GetString(buffer.GetBuffer(), 0, checked((int)buffer.Length));
    }
}
