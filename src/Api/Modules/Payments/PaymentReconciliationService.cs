using System.Text.Json;
using Api.Domain;
using Api.Infrastructure;
using Api.Infrastructure.Outbox;
using Api.Modules.Notifications;
using Hangfire;
using Microsoft.EntityFrameworkCore;

namespace Api.Modules.Payments;

public interface IPaymentReconciliationService
{
    [DisableConcurrentExecution(timeoutInSeconds: 3_600)]
    Task ReconcileAsync(CancellationToken cancellationToken = default);
}

/// <summary>
/// Checks every order owned by the configured gateway individually. This keeps
/// reconciliation scoped to platform payments even when a test merchant is
/// shared with unrelated integrations.
/// </summary>
public sealed class PaymentReconciliationService(
    AppDbContext db,
    IPaymentGateway gateway,
    IOutboxNudge outboxNudge,
    ILogger<PaymentReconciliationService> logger) : IPaymentReconciliationService
{
    public async Task ReconcileAsync(CancellationToken cancellationToken = default)
    {
        var paymentIds = await db.Payments
            .AsNoTracking()
            .Where(payment => payment.Provider == gateway.Provider
                && payment.ProviderReference != null)
            .OrderBy(payment => payment.Id)
            .Select(payment => payment.Id)
            .ToListAsync(cancellationToken);
        var mismatchedPaymentIds = new List<long>();

        foreach (var paymentId in paymentIds)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var before = await PaymentReconciliationSnapshot.LoadAsync(
                db,
                paymentId,
                cancellationToken);
            if (before is null)
            {
                continue;
            }

            PaymentGatewayStatus? provider = null;
            var providerOrderMissing = false;
            try
            {
                provider = await gateway.GetStatusAsync(
                    before.ProviderReference,
                    cancellationToken);
            }
            catch (PaymentGatewayOrderNotFoundException)
            {
                providerOrderMissing = true;
            }

            var after = await PaymentReconciliationSnapshot.LoadAsync(
                db,
                paymentId,
                cancellationToken);
            if (after is null || after != before)
            {
                logger.LogInformation(
                    "Skipped payment {PaymentId} because its local state changed during reconciliation",
                    paymentId);
                continue;
            }

            var differences = providerOrderMissing
                ? ["provider order is missing"]
                : PaymentReconciliationSnapshot.Compare(after, provider!);
            if (differences.Count == 0)
            {
                continue;
            }

            mismatchedPaymentIds.Add(paymentId);
            logger.LogWarning(
                "Payment reconciliation mismatch for payment {PaymentId}: {Differences}",
                paymentId,
                string.Join("; ", differences));
        }

        var pendingPayloads = await db.OutboxMessages
            .AsNoTracking()
            .Where(message => message.Type == OutboxMessageTypes.PaymentReconciliationMismatch
                && message.ProcessedAtUtc == null)
            .Select(message => message.PayloadJson)
            .ToListAsync(cancellationToken);
        var pendingPaymentIds = pendingPayloads
            .Select(PaymentReconciliationAlertHandler.TryReadPaymentId)
            .Where(paymentId => paymentId is not null)
            .Select(paymentId => paymentId!.Value)
            .ToHashSet();
        var queuedCount = 0;
        foreach (var paymentId in mismatchedPaymentIds.Where(id => !pendingPaymentIds.Contains(id)))
        {
            db.OutboxMessages.Add(OutboxMessage.Create(
                OutboxMessageTypes.PaymentReconciliationMismatch,
                new { paymentId }));
            queuedCount++;
        }

        if (queuedCount > 0)
        {
            await db.SaveChangesAsync(cancellationToken);
            outboxNudge.Nudge();
        }

        logger.LogInformation(
            "Reconciled {PaymentCount} provider payments; found {MismatchCount} mismatches",
            paymentIds.Count,
            mismatchedPaymentIds.Count);
    }
}

/// <summary>
/// Rechecks a detected mismatch at delivery time, then renders current local
/// and provider values. If concurrent payment work resolved the difference,
/// the stale alert completes without notifying operations.
/// </summary>
public sealed class PaymentReconciliationAlertHandler(
    AppDbContext db,
    IPaymentGateway gateway,
    IOpsAlerter opsAlerter) : IOutboxMessageHandler
{
    public string Type => OutboxMessageTypes.PaymentReconciliationMismatch;

    public async Task HandleAsync(OutboxMessage message, CancellationToken cancellationToken)
    {
        var paymentId = TryReadPaymentId(message.PayloadJson)
            ?? throw new InvalidOperationException(
                "Payment reconciliation payload is missing a valid paymentId.");
        var before = await PaymentReconciliationSnapshot.LoadAsync(db, paymentId, cancellationToken);
        if (before is null || before.Provider != gateway.Provider)
        {
            return;
        }

        PaymentGatewayStatus? provider = null;
        IReadOnlyList<string> differences;
        try
        {
            provider = await gateway.GetStatusAsync(before.ProviderReference, cancellationToken);
            differences = PaymentReconciliationSnapshot.Compare(before, provider);
        }
        catch (PaymentGatewayOrderNotFoundException)
        {
            differences = ["provider order is missing"];
        }

        var after = await PaymentReconciliationSnapshot.LoadAsync(db, paymentId, cancellationToken);
        if (after is null || after != before || differences.Count == 0)
        {
            return;
        }

        var publicCode = await db.Bookings
            .AsNoTracking()
            .Where(booking => booking.Id == after.BookingId)
            .Select(booking => booking.PublicCode)
            .SingleAsync(cancellationToken);
        var providerText = provider is null
            ? "order not found"
            : $"{provider.Status}, {provider.AmountTetri} tetri {provider.Currency}, "
                + $"reversed {provider.ReversedAmountTetri} tetri";

        await opsAlerter.AlertAsync($"""
            🚨 Payment reconciliation mismatch. Manual review is required.
            Booking: {publicCode}
            Payment: {after.PaymentId}
            Provider order: {after.ProviderReference}
            Local: {after.Status}, {after.AmountTetri} tetri GEL, reversed {after.ReversedAmountTetri} tetri
            Provider: {providerText}
            Differences: {string.Join("; ", differences)}
            """, cancellationToken);
    }

    internal static long? TryReadPaymentId(string payloadJson)
    {
        try
        {
            using var payload = JsonDocument.Parse(payloadJson);
            if (payload.RootElement.TryGetProperty("paymentId", out var value)
                && value.TryGetInt64(out var paymentId)
                && paymentId > 0)
            {
                return paymentId;
            }
        }
        catch (JsonException)
        {
            return null;
        }

        return null;
    }
}

internal sealed record PaymentReconciliationSnapshot(
    long PaymentId,
    long BookingId,
    string Provider,
    string ProviderReference,
    int AmountTetri,
    PaymentStatus Status,
    int ReversedAmountTetri)
{
    public static async Task<PaymentReconciliationSnapshot?> LoadAsync(
        AppDbContext db,
        long paymentId,
        CancellationToken cancellationToken)
    {
        var payment = await db.Payments
            .AsNoTracking()
            .Where(row => row.Id == paymentId && row.ProviderReference != null)
            .Select(row => new
            {
                row.Id,
                row.BookingId,
                row.Provider,
                row.ProviderReference,
                row.AmountTetri,
                row.Status,
                ReversedAmountTetri = db.Refunds
                    .Where(refund => refund.PaymentId == row.Id
                        && refund.Status == RefundStatus.Succeeded)
                    .Sum(refund => (int?)refund.AmountTetri) ?? 0,
            })
            .SingleOrDefaultAsync(cancellationToken);

        return payment is null
            ? null
            : new PaymentReconciliationSnapshot(
                payment.Id,
                payment.BookingId,
                payment.Provider,
                payment.ProviderReference!,
                payment.AmountTetri,
                payment.Status,
                payment.ReversedAmountTetri);
    }

    public static IReadOnlyList<string> Compare(
        PaymentReconciliationSnapshot local,
        PaymentGatewayStatus provider)
    {
        var differences = new List<string>();
        if (provider.ProviderReference != local.ProviderReference)
        {
            differences.Add("provider reference differs");
        }
        if (provider.Status != local.Status)
        {
            differences.Add($"status local={local.Status} provider={provider.Status}");
        }
        if (provider.AmountTetri != local.AmountTetri)
        {
            differences.Add($"amount local={local.AmountTetri} provider={provider.AmountTetri}");
        }
        if (provider.Currency != "GEL")
        {
            differences.Add($"currency local=GEL provider={provider.Currency}");
        }
        if (provider.ReversedAmountTetri != local.ReversedAmountTetri)
        {
            differences.Add(
                $"reversed local={local.ReversedAmountTetri} provider={provider.ReversedAmountTetri}");
        }

        return differences;
    }
}
