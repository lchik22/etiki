using System.Globalization;
using System.Text.Json;
using Api.Domain;
using Api.Infrastructure;
using Api.Infrastructure.Outbox;
using Microsoft.EntityFrameworkCore;

namespace Api.Modules.Notifications;

/// <summary>
/// Renders a custom trip request into the ops channel from current database
/// values. The alert carries the traveler's contact details because the ops
/// channel is where these requests are worked; the outbox payload stays an
/// identifier.
/// </summary>
public sealed class TelegramCustomTripRequestHandler(
    AppDbContext db,
    IOpsAlerter opsAlerter) : IOutboxMessageHandler
{
    public string Type => OutboxMessageTypes.OpsCustomTripRequest;

    public async Task HandleAsync(OutboxMessage message, CancellationToken cancellationToken)
    {
        var requestId = ReadRequestId(message.PayloadJson);
        var request = await db.CustomTripRequests
            .AsNoTracking()
            .SingleOrDefaultAsync(row => row.Id == requestId, cancellationToken)
            ?? throw new InvalidOperationException($"Custom trip request {requestId} does not exist.");

        await opsAlerter.AlertAsync(Render(request), cancellationToken);
    }

    private static string Render(CustomTripRequest request) =>
        $"""
        🧭 New custom trip request (#{request.Id})
        Name: {request.Name}
        Email: {request.Email}
        Phone: {request.Phone}
        Dates: {FormatDates(request.DateFrom, request.DateTo)}
        Travelers: {FormatOptional(request.Pax?.ToString(CultureInfo.InvariantCulture))}
        Budget: {FormatBudget(request.BudgetTetri)}

        {request.Description}
        """;

    private static string FormatDates(DateOnly? from, DateOnly? to) => (from, to) switch
    {
        (null, null) => NotGiven,
        ({ } start, null) => $"from {start:yyyy-MM-dd}",
        (null, { } end) => $"until {end:yyyy-MM-dd}",
        ({ } start, { } end) when start == end => start.ToString("yyyy-MM-dd"),
        ({ } start, { } end) => $"{start:yyyy-MM-dd} — {end:yyyy-MM-dd}",
    };

    private static string FormatBudget(int? budgetTetri) =>
        budgetTetri is { } tetri
            ? $"{(tetri / 100m).ToString("0.00", CultureInfo.InvariantCulture)} GEL"
            : NotGiven;

    private static string FormatOptional(string? value) =>
        string.IsNullOrWhiteSpace(value) ? NotGiven : value;

    private const string NotGiven = "not given";

    private static long ReadRequestId(string payloadJson)
    {
        using var payload = JsonDocument.Parse(payloadJson);
        if (!payload.RootElement.TryGetProperty("requestId", out var value)
            || !value.TryGetInt64(out var requestId))
        {
            throw new InvalidOperationException("Custom trip request alert payload is missing requestId.");
        }

        return requestId;
    }
}
