using Microsoft.Extensions.Primitives;
using Serilog.Context;

namespace Api.Infrastructure;

/// <summary>
/// Ensures every request carries a correlation id: an acceptable client-supplied
/// <c>X-Correlation-Id</c> is echoed back, otherwise a new id is generated. The id is
/// attached to the response and to every log event written during the request.
/// </summary>
public sealed class CorrelationIdMiddleware(RequestDelegate next)
{
    public const string HeaderName = "X-Correlation-Id";

    // Anything longer is replaced so a hostile header cannot bloat logs.
    private const int MaxLength = 64;

    public async Task InvokeAsync(HttpContext context)
    {
        var correlationId = ResolveCorrelationId(context.Request);
        context.Response.Headers[HeaderName] = correlationId;

        using (LogContext.PushProperty("CorrelationId", correlationId))
        {
            await next(context);
        }
    }

    private static string ResolveCorrelationId(HttpRequest request)
    {
        if (request.Headers.TryGetValue(HeaderName, out StringValues incoming))
        {
            var value = incoming.ToString();
            if (!string.IsNullOrWhiteSpace(value) && value.Length <= MaxLength)
            {
                return value;
            }
        }

        return Guid.NewGuid().ToString("N");
    }
}
