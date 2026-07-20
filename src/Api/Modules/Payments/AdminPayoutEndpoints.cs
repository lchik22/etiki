using Api.Domain;
using Api.Infrastructure;
using Api.Modules.Identity;
using FluentValidation;
using Microsoft.EntityFrameworkCore;

namespace Api.Modules.Payments;

public sealed record MarkPayoutPaidRequest(string BankReference);

public sealed class MarkPayoutPaidRequestValidator : AbstractValidator<MarkPayoutPaidRequest>
{
    public MarkPayoutPaidRequestValidator()
    {
        RuleFor(request => request.BankReference)
            .Must(reference => !string.IsNullOrWhiteSpace(reference))
            .WithMessage("Bank reference is required.")
            .MaximumLength(128);
    }
}

public sealed record AdminPayoutItemResponse(
    long Id,
    long BookingId,
    string PublicCode,
    string RouteTitle,
    DateOnly TravelDate,
    string BookingStatus,
    string CollectedBy,
    decimal CommissionPct,
    int GrossTetri,
    int CommissionTetri,
    int NetTetri);

public sealed record AdminPayoutResponse(
    long Id,
    long DriverId,
    string DriverName,
    DateOnly PeriodFrom,
    DateOnly PeriodTo,
    int TotalTetri,
    string Status,
    string? BankReference,
    DateTime? PaidAtUtc,
    IReadOnlyList<AdminPayoutItemResponse> Items);

public sealed record AdminPayoutListResponse(
    int Total,
    int Page,
    int PageSize,
    IReadOnlyList<AdminPayoutResponse> Items);

public sealed record PayoutSettlementResponse(
    long Id,
    string Status,
    string BankReference,
    DateTime PaidAtUtc);

public static class AdminPayoutEndpoints
{
    private const int MaxPageSize = 100;

    public static IEndpointRouteBuilder MapAdminPayoutEndpoints(this IEndpointRouteBuilder app)
    {
        var group = app.MapGroup("/api/v1/admin/payouts")
            .RequireAuthorization(AuthPolicies.Admin);

        group.MapGet("/", ListPayouts);
        group.MapPost("/{id:long}/mark-paid", MarkPaid)
            .WithValidation<MarkPayoutPaidRequest>();

        return app;
    }

    private static async Task<IResult> ListPayouts(
        HttpResponse response,
        AppDbContext db,
        CancellationToken cancellationToken,
        string status = "all",
        int page = 1,
        int pageSize = 20)
    {
        NoStore(response);
        if (page < 1 || pageSize is < 1 or > MaxPageSize)
        {
            return TypedResults.Problem(
                title: "Invalid pagination.",
                detail: $"Page must be positive and pageSize must be between 1 and {MaxPageSize}.",
                statusCode: StatusCodes.Status400BadRequest);
        }
        if (status is not ("all" or "pending" or "paid"))
        {
            return TypedResults.Problem(
                title: "Unknown payout status.",
                detail: "Use 'all', 'pending', or 'paid'.",
                statusCode: StatusCodes.Status400BadRequest);
        }

        var query = db.Payouts.AsNoTracking();
        query = status switch
        {
            "pending" => query.Where(payout => payout.PaidAtUtc == null),
            "paid" => query.Where(payout => payout.PaidAtUtc != null),
            _ => query,
        };
        var total = await query.CountAsync(cancellationToken);
        var headers = await query
            .OrderBy(payout => payout.PaidAtUtc != null)
            .ThenByDescending(payout => payout.PeriodFrom)
            .ThenBy(payout => payout.Driver.DisplayName)
            .ThenBy(payout => payout.Id)
            .Skip((page - 1) * pageSize)
            .Take(pageSize)
            .Select(payout => new
            {
                payout.Id,
                payout.DriverId,
                DriverName = payout.Driver.DisplayName,
                payout.PeriodFrom,
                payout.PeriodTo,
                payout.TotalTetri,
                payout.BankReference,
                payout.PaidAtUtc,
            })
            .ToListAsync(cancellationToken);
        var payoutIds = headers.Select(header => header.Id).ToList();
        var itemRows = payoutIds.Count == 0
            ? []
            : await db.PayoutItems
                .AsNoTracking()
                .Where(item => payoutIds.Contains(item.PayoutId))
                .OrderBy(item => item.Booking.TravelDate)
                .ThenBy(item => item.BookingId)
                .Select(item => new
                {
                    item.PayoutId,
                    item.Id,
                    item.BookingId,
                    item.Booking.PublicCode,
                    RouteTitle = item.Booking.RouteProduct.TitleEn,
                    item.Booking.TravelDate,
                    item.Booking.Status,
                    item.Booking.CollectedBy,
                    CommissionPct = item.Booking.CommissionPct!.Value,
                    item.GrossTetri,
                    item.CommissionTetri,
                    item.NetTetri,
                })
                .ToListAsync(cancellationToken);
        var itemsByPayout = itemRows
            .GroupBy(item => item.PayoutId)
            .ToDictionary(
                group => group.Key,
                group => group.Select(item => new AdminPayoutItemResponse(
                    item.Id,
                    item.BookingId,
                    item.PublicCode,
                    item.RouteTitle,
                    item.TravelDate,
                    BookingStatusValue(item.Status),
                    CollectedByValue(item.CollectedBy),
                    item.CommissionPct,
                    item.GrossTetri,
                    item.CommissionTetri,
                    item.NetTetri))
                    .ToList());
        var items = headers.Select(header => new AdminPayoutResponse(
            header.Id,
            header.DriverId,
            header.DriverName,
            header.PeriodFrom,
            header.PeriodTo,
            header.TotalTetri,
            header.PaidAtUtc is null ? "pending" : "paid",
            header.BankReference,
            header.PaidAtUtc,
            itemsByPayout.GetValueOrDefault(header.Id, [])))
            .ToList();

        return TypedResults.Ok(new AdminPayoutListResponse(
            total,
            page,
            pageSize,
            items));
    }

    private static async Task<IResult> MarkPaid(
        long id,
        MarkPayoutPaidRequest request,
        HttpResponse response,
        AppDbContext db,
        TimeProvider timeProvider,
        CancellationToken cancellationToken)
    {
        NoStore(response);
        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
        var payout = await db.Payouts
            .FromSqlInterpolated($$"""
                SELECT * FROM "Payouts"
                WHERE "Id" = {{id}}
                FOR UPDATE
                """)
            .SingleOrDefaultAsync(cancellationToken);
        if (payout is null)
        {
            await transaction.RollbackAsync(cancellationToken);
            return TypedResults.NotFound();
        }

        var bankReference = request.BankReference.Trim();
        if (payout.PaidAtUtc is { } settledAt)
        {
            await transaction.RollbackAsync(cancellationToken);
            if (string.Equals(payout.BankReference, bankReference, StringComparison.Ordinal))
            {
                return TypedResults.Ok(new PayoutSettlementResponse(
                    payout.Id,
                    "paid",
                    payout.BankReference!,
                    settledAt));
            }

            return TypedResults.Problem(
                title: "Payout is already settled.",
                detail: "A settled payout cannot be assigned a different bank reference.",
                statusCode: StatusCodes.Status409Conflict);
        }

        var now = timeProvider.GetUtcNow().UtcDateTime;
        payout.BankReference = bankReference;
        payout.PaidAtUtc = now;
        payout.UpdatedAtUtc = now;
        await db.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);

        return TypedResults.Ok(new PayoutSettlementResponse(
            payout.Id,
            "paid",
            bankReference,
            now));
    }

    private static string BookingStatusValue(BookingStatus status) => status switch
    {
        BookingStatus.Completed => "completed",
        BookingStatus.CancelledByTraveler => "cancelled_by_traveler",
        _ => throw new ArgumentOutOfRangeException(nameof(status), status, null),
    };

    private static string CollectedByValue(CollectedBy collectedBy) => collectedBy switch
    {
        CollectedBy.Platform => "platform",
        CollectedBy.Driver => "driver",
        _ => throw new ArgumentOutOfRangeException(nameof(collectedBy), collectedBy, null),
    };

    private static void NoStore(HttpResponse response) => response.Headers.CacheControl = "no-store";
}
