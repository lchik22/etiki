using Api.Infrastructure;
using Api.Infrastructure.Auditing;
using Api.Modules.Identity;
using FluentValidation;

namespace Api.Modules.Compliance;

public sealed record TravelerErasureRequest(string Email);

public sealed class TravelerErasureRequestValidator : AbstractValidator<TravelerErasureRequest>
{
    public TravelerErasureRequestValidator()
    {
        RuleFor(request => request.Email).NotEmpty().EmailAddress().MaximumLength(320);
    }
}

public sealed record TravelerErasureResponse(
    long Id,
    int AccountCount,
    int BookingCount,
    int ReviewCount,
    int CustomTripRequestCount,
    int ConsentRecordCount,
    int EmailLogCount,
    DateTime AtUtc);

public static class ComplianceEndpoints
{
    public static IEndpointRouteBuilder MapComplianceEndpoints(this IEndpointRouteBuilder app)
    {
        app.MapPost("/api/v1/admin/compliance/traveler-erasures", EraseTraveler)
            .WithValidation<TravelerErasureRequest>()
            .RequireAuthorization(AuthPolicies.Admin);
        return app;
    }

    private static async Task<IResult> EraseTraveler(
        TravelerErasureRequest request,
        ICurrentActor actor,
        ITravelerErasureService service,
        CancellationToken cancellationToken)
    {
        var actorId = actor.UserId
            ?? throw new InvalidOperationException("An authenticated admin user id is required.");
        var result = await service.EraseAsync(request.Email, actorId, cancellationToken);
        if (result.Erasure is { } erasure)
        {
            return TypedResults.Ok(new TravelerErasureResponse(
                erasure.Id,
                erasure.AccountCount,
                erasure.BookingCount,
                erasure.ReviewCount,
                erasure.CustomTripRequestCount,
                erasure.ConsentRecordCount,
                erasure.EmailLogCount,
                erasure.AtUtc));
        }

        return result.Outcome switch
        {
            TravelerErasureOutcome.NotFound => TypedResults.Problem(
                title: "Traveler data was not found.",
                statusCode: StatusCodes.Status404NotFound),
            TravelerErasureOutcome.ActiveBookings => TypedResults.Problem(
                title: "Traveler data cannot be erased yet.",
                detail: "Resolve every matching active booking before erasure.",
                statusCode: StatusCodes.Status409Conflict),
            TravelerErasureOutcome.ProtectedAccount => TypedResults.Problem(
                title: "This account cannot use traveler erasure.",
                detail: "Administrator and driver records require their dedicated offboarding process.",
                statusCode: StatusCodes.Status409Conflict),
            _ => throw new ArgumentOutOfRangeException(nameof(result.Outcome), result.Outcome, null),
        };
    }
}
