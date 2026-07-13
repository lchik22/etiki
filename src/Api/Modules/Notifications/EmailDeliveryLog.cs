using Api.Domain;
using Api.Infrastructure;
using Microsoft.EntityFrameworkCore;

namespace Api.Modules.Notifications;

internal static class EmailDeliveryLog
{
    public static Task<bool> WasSentAsync(
        AppDbContext db,
        string? deliveryKey,
        CancellationToken cancellationToken) =>
        deliveryKey is null
            ? Task.FromResult(false)
            : db.EmailLogs.AnyAsync(
                entry => entry.DeliveryKey == deliveryKey && entry.Status == EmailSendStatus.Sent,
                cancellationToken);
}
