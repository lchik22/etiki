using System.Text.Json;
using Api.Domain;
using Api.Infrastructure;
using Api.Infrastructure.Outbox;
using Microsoft.EntityFrameworkCore;

namespace Api.Modules.Notifications;

/// <summary>
/// Renders a driver application into the ops channel from current database
/// values. The alert carries the applicant's contact details because the ops
/// channel is where vetting starts; the outbox payload stays an identifier.
/// </summary>
public sealed class TelegramDriverApplicationHandler(
    AppDbContext db,
    IOpsAlerter opsAlerter) : IOutboxMessageHandler
{
    public string Type => OutboxMessageTypes.OpsDriverApplication;

    public async Task HandleAsync(OutboxMessage message, CancellationToken cancellationToken)
    {
        var applicationId = ReadApplicationId(message.PayloadJson);
        var application = await db.DriverApplications
            .AsNoTracking()
            .SingleOrDefaultAsync(row => row.Id == applicationId, cancellationToken)
            ?? throw new InvalidOperationException($"Driver application {applicationId} does not exist.");

        await opsAlerter.AlertAsync(Render(application), cancellationToken);
    }

    private static string Render(DriverApplication application) =>
        $"""
        🚗 New driver application (#{application.Id})
        Name: {application.Name}
        Email: {application.Email}
        Phone: {application.Phone}
        City: {application.City}
        Languages: {application.Languages}

        Vehicle: {application.VehicleDesc}
        """;

    private static long ReadApplicationId(string payloadJson)
    {
        using var payload = JsonDocument.Parse(payloadJson);
        if (!payload.RootElement.TryGetProperty("applicationId", out var value)
            || !value.TryGetInt64(out var applicationId))
        {
            throw new InvalidOperationException("Driver application alert payload is missing applicationId.");
        }

        return applicationId;
    }
}
