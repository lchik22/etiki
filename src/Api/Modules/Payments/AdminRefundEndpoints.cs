using System.Globalization;
using Api.Domain;
using Api.Infrastructure;
using Api.Infrastructure.Outbox;
using Api.Modules.Identity;
using FluentValidation;
using Microsoft.EntityFrameworkCore;

namespace Api.Modules.Payments;

public sealed record AdminRefundRequest(int AmountTetri, string Reason);

public sealed class AdminRefundRequestValidator : AbstractValidator<AdminRefundRequest>
{
    public AdminRefundRequestValidator()
    {
        RuleFor(request => request.AmountTetri).GreaterThan(0);
        RuleFor(request => request.Reason)
            .Must(reason => !string.IsNullOrWhiteSpace(reason))
            .WithMessage("Reason is required.")
            .MaximumLength(256);
    }
}

public sealed record AdminRefundResponse(
    long Id,
    int AmountTetri,
    string Reason,
    string Status,
    string? ProviderReference,
    DateTime CreatedAtUtc,
    DateTime UpdatedAtUtc);

public sealed record AdminRefundOverviewResponse(
    long PaymentId,
    string PaymentStatus,
    int PaymentAmountTetri,
    int RefundableTetri,
    bool CanRefund,
    IReadOnlyList<AdminRefundResponse> Refunds);

public static class AdminRefundEndpoints
{
    public static IEndpointRouteBuilder MapAdminRefundEndpoints(this IEndpointRouteBuilder app)
    {
        var group = app.MapGroup("/api/v1/admin/bookings/{bookingId:long}/refunds")
            .RequireAuthorization(AuthPolicies.Admin);

        group.MapGet("/", GetRefunds);
        group.MapPost("/", CreateRefund)
            .WithValidation<AdminRefundRequest>();

        return app;
    }

    private static async Task<IResult> GetRefunds(
        long bookingId,
        HttpResponse response,
        AppDbContext db,
        CancellationToken cancellationToken)
    {
        NoStore(response);
        var overview = await LoadOverviewAsync(db, bookingId, cancellationToken);
        return overview is null ? TypedResults.NotFound() : TypedResults.Ok(overview);
    }

    private static async Task<IResult> CreateRefund(
        long bookingId,
        AdminRefundRequest request,
        HttpResponse response,
        AppDbContext db,
        IPaymentGateway gateway,
        TimeProvider timeProvider,
        IOutboxNudge outboxNudge,
        CancellationToken cancellationToken)
    {
        NoStore(response);
        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
        var payment = await db.Payments
            .FromSqlInterpolated($$"""
                SELECT * FROM "Payments"
                WHERE "BookingId" = {{bookingId}}
                FOR UPDATE
                """)
            .SingleOrDefaultAsync(cancellationToken);
        if (payment is null)
        {
            await transaction.RollbackAsync(cancellationToken);
            return TypedResults.NotFound();
        }

        if (payment.Provider != gateway.Provider)
        {
            await transaction.RollbackAsync(cancellationToken);
            return Conflict(
                "Payment provider is unavailable.",
                "The configured payment provider cannot refund this payment.");
        }
        if (payment.Status is not PaymentStatus.Authorized and not PaymentStatus.Captured)
        {
            await transaction.RollbackAsync(cancellationToken);
            return Conflict(
                "Payment cannot be refunded.",
                $"A payment in status {PaymentStatusValue(payment.Status)} cannot be reversed.");
        }

        var refunds = await db.Refunds
            .Where(row => row.PaymentId == payment.Id)
            .ToListAsync(cancellationToken);
        if (refunds.Any(row => row.Status == RefundStatus.Initiated))
        {
            await transaction.RollbackAsync(cancellationToken);
            return Conflict(
                "A refund is already in progress.",
                "Wait for the current provider reversal to resolve before starting another refund.");
        }

        var succeededTetri = refunds
            .Where(row => row.Status == RefundStatus.Succeeded)
            .Sum(row => row.AmountTetri);
        var refundableTetri = payment.AmountTetri - succeededTetri;
        if (request.AmountTetri > refundableTetri)
        {
            await transaction.RollbackAsync(cancellationToken);
            return TypedResults.Problem(
                title: "Refund amount is too large.",
                detail: "The refund cannot exceed the payment's remaining refundable amount.",
                statusCode: StatusCodes.Status422UnprocessableEntity);
        }
        if (payment.Status == PaymentStatus.Authorized && request.AmountTetri != refundableTetri)
        {
            await transaction.RollbackAsync(cancellationToken);
            return TypedResults.Problem(
                title: "Authorization requires a full reversal.",
                detail: "An uncaptured authorization cannot be partially refunded.",
                statusCode: StatusCodes.Status422UnprocessableEntity);
        }

        var now = timeProvider.GetUtcNow().UtcDateTime;
        var refund = new Refund
        {
            PaymentId = payment.Id,
            SourceKey = $"manual:{Guid.NewGuid():N}",
            AmountTetri = request.AmountTetri,
            Reason = request.Reason.Trim(),
            Status = RefundStatus.Initiated,
            CreatedAtUtc = now,
            UpdatedAtUtc = now,
        };
        db.Refunds.Add(refund);
        await db.SaveChangesAsync(cancellationToken);
        refund.ProviderReference = refund.Id.ToString(CultureInfo.InvariantCulture);

        db.OutboxMessages.Add(OutboxMessage.Create(
            OutboxMessageTypes.PaymentInitiateRefund,
            new { refundId = refund.Id }));
        await db.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        outboxNudge.Nudge();

        var overview = await LoadOverviewAsync(db, bookingId, cancellationToken)
            ?? throw new InvalidOperationException(
                $"Payment {payment.Id} could not be loaded after refund creation.");
        return TypedResults.Accepted(
            $"/api/v1/admin/bookings/{bookingId}/refunds",
            overview);
    }

    private static async Task<AdminRefundOverviewResponse?> LoadOverviewAsync(
        AppDbContext db,
        long bookingId,
        CancellationToken cancellationToken)
    {
        var payment = await db.Payments
            .AsNoTracking()
            .SingleOrDefaultAsync(row => row.BookingId == bookingId, cancellationToken);
        if (payment is null)
        {
            return null;
        }

        var refunds = await db.Refunds
            .AsNoTracking()
            .Where(row => row.PaymentId == payment.Id)
            .OrderBy(row => row.Id)
            .ToListAsync(cancellationToken);
        var activeTetri = refunds
            .Where(row => row.Status != RefundStatus.Failed)
            .Sum(row => row.AmountTetri);
        var hasInitiated = refunds.Any(row => row.Status == RefundStatus.Initiated);
        var reversibleStatus = payment.Status is PaymentStatus.Authorized or PaymentStatus.Captured;
        var canRefund = reversibleStatus
            && !hasInitiated
            && activeTetri < payment.AmountTetri;

        return new AdminRefundOverviewResponse(
            payment.Id,
            PaymentStatusValue(payment.Status),
            payment.AmountTetri,
            reversibleStatus ? Math.Max(0, payment.AmountTetri - activeTetri) : 0,
            canRefund,
            refunds.Select(row => new AdminRefundResponse(
                row.Id,
                row.AmountTetri,
                row.Reason,
                RefundStatusValue(row.Status),
                row.ProviderReference,
                row.CreatedAtUtc,
                row.UpdatedAtUtc))
                .ToList());
    }

    private static string PaymentStatusValue(PaymentStatus status) => status switch
    {
        PaymentStatus.Created => "created",
        PaymentStatus.Pending => "pending",
        PaymentStatus.Authorized => "authorized",
        PaymentStatus.Captured => "captured",
        PaymentStatus.Failed => "failed",
        PaymentStatus.Voided => "voided",
        _ => throw new ArgumentOutOfRangeException(nameof(status), status, null),
    };

    private static string RefundStatusValue(RefundStatus status) => status switch
    {
        RefundStatus.Initiated => "initiated",
        RefundStatus.Succeeded => "succeeded",
        RefundStatus.Failed => "failed",
        _ => throw new ArgumentOutOfRangeException(nameof(status), status, null),
    };

    private static IResult Conflict(string title, string detail) => TypedResults.Problem(
        title: title,
        detail: detail,
        statusCode: StatusCodes.Status409Conflict);

    private static void NoStore(HttpResponse response) => response.Headers.CacheControl = "no-store";
}
