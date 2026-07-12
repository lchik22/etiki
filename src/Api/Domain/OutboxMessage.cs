using System.Text.Json;

namespace Api.Domain;

/// <summary>
/// A business-critical side effect (dispatch send, lifecycle email, ops alert)
/// recorded in the same transaction as the state change that caused it, then
/// delivered asynchronously with retries. This closes the dual-write gap: a
/// committed transition can never lose its side effect to a failed external
/// call, and a crashed process picks up where it left off.
///
/// Payloads carry identifiers only — never contact details or rendered
/// content. Handlers load fresh data at delivery time, which also means a
/// retried message never sends stale details.
/// </summary>
public class OutboxMessage
{
    public long Id { get; set; }

    public string Type { get; set; } = null!;

    public string PayloadJson { get; set; } = null!;

    public DateTime CreatedAtUtc { get; set; } = DateTime.UtcNow;

    /// <summary>Set once the handler succeeded; processed rows are purged after a retention window.</summary>
    public DateTime? ProcessedAtUtc { get; set; }

    public int Attempts { get; set; }

    /// <summary>Earliest instant the next delivery attempt may run; backoff pushes it out on failure.</summary>
    public DateTime? NextAttemptAtUtc { get; set; }

    public string? LastError { get; set; }

    public static OutboxMessage Create(string type, object payload) => new()
    {
        Type = type,
        PayloadJson = JsonSerializer.Serialize(payload, JsonSerializerOptions.Web),
    };
}
