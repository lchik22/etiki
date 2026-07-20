using Microsoft.AspNetCore.Http.Features;
using Microsoft.Extensions.Options;

namespace Api.Infrastructure.Uploads;

public sealed class MultipartBodyLimitMiddleware(
    RequestDelegate next,
    IOptions<FormOptions> formOptions)
{
    public async Task InvokeAsync(HttpContext context)
    {
        var request = context.Request;
        if (request.HasFormContentType
            && request.ContentLength > formOptions.Value.MultipartBodyLengthLimit)
        {
            await Results.Problem(
                title: "Upload is too large.",
                detail: "The multipart request exceeds the server upload limit.",
                statusCode: StatusCodes.Status413PayloadTooLarge)
                .ExecuteAsync(context);
            return;
        }

        await next(context);
    }
}
