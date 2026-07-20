using System.Text;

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

        // Checkout, refunds, and payout endpoints are added with their payment flows.
        return app;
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
