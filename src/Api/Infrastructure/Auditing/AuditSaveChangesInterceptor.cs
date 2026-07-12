using System.Text.Json;
using Api.Domain;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.ChangeTracking;
using Microsoft.EntityFrameworkCore.Diagnostics;

namespace Api.Infrastructure.Auditing;

/// <summary>
/// Writes an <see cref="AuditLogEntry"/> for every create, update, and delete of
/// an allowlisted entity type (<see cref="AuditPolicy"/>). Changes are captured
/// before the save (original values are still available) and the audit rows are
/// written immediately after it, once database-generated ids exist for inserts.
/// </summary>
public sealed class AuditSaveChangesInterceptor(ICurrentActor actor) : SaveChangesInterceptor
{
    // Field names enter the diff as dictionary keys; camel-casing them keeps the
    // JSON uniform with the API's response casing.
    private static readonly JsonSerializerOptions DiffSerializerOptions =
        new(JsonSerializerDefaults.Web) { DictionaryKeyPolicy = JsonNamingPolicy.CamelCase };

    private readonly List<PendingAudit> _pending = [];
    private bool _writingAuditRows;

    public override InterceptionResult<int> SavingChanges(
        DbContextEventData eventData, InterceptionResult<int> result)
    {
        Capture(eventData.Context);
        return result;
    }

    public override ValueTask<InterceptionResult<int>> SavingChangesAsync(
        DbContextEventData eventData,
        InterceptionResult<int> result,
        CancellationToken cancellationToken = default)
    {
        Capture(eventData.Context);
        return ValueTask.FromResult(result);
    }

    public override int SavedChanges(SaveChangesCompletedEventData eventData, int result)
    {
        WritePending(eventData.Context);
        return result;
    }

    public override async ValueTask<int> SavedChangesAsync(
        SaveChangesCompletedEventData eventData,
        int result,
        CancellationToken cancellationToken = default)
    {
        await WritePendingAsync(eventData.Context, cancellationToken);
        return result;
    }

    public override void SaveChangesFailed(DbContextErrorEventData eventData) => _pending.Clear();

    public override Task SaveChangesFailedAsync(
        DbContextErrorEventData eventData, CancellationToken cancellationToken = default)
    {
        _pending.Clear();
        return Task.CompletedTask;
    }

    private void Capture(DbContext? context)
    {
        if (context is null || _writingAuditRows)
        {
            return;
        }

        foreach (var entry in context.ChangeTracker.Entries())
        {
            if (!AuditPolicy.IsAudited(entry.Metadata.ClrType))
            {
                continue;
            }

            var pending = entry.State switch
            {
                EntityState.Added => new PendingAudit(entry, AuditAction.Created, null),
                EntityState.Modified => CaptureUpdate(entry),
                EntityState.Deleted => new PendingAudit(entry, AuditAction.Deleted, Snapshot(entry, original: true)),
                _ => null,
            };
            if (pending is not null)
            {
                _pending.Add(pending);
            }
        }
    }

    private static PendingAudit? CaptureUpdate(EntityEntry entry)
    {
        var type = entry.Metadata.ClrType;
        var changes = new Dictionary<string, object?>();
        foreach (var property in entry.Properties)
        {
            var name = property.Metadata.Name;
            if (!property.IsModified
                || AuditPolicy.IsExcluded(name)
                || Equals(property.OriginalValue, property.CurrentValue))
            {
                continue;
            }

            changes[name] = AuditPolicy.IsMasked(type, name)
                ? new { from = AuditPolicy.Mask, to = AuditPolicy.Mask }
                : new { from = property.OriginalValue, to = property.CurrentValue };
        }

        // An update touching only excluded fields is bookkeeping, not a change.
        return changes.Count == 0
            ? null
            : new PendingAudit(entry, AuditAction.Updated, new() { ["changes"] = changes });
    }

    /// <summary>Field values of the row, redacted; used for creates and deletes.</summary>
    private static Dictionary<string, object?> Snapshot(EntityEntry entry, bool original)
    {
        var type = entry.Metadata.ClrType;
        var values = new Dictionary<string, object?>();
        foreach (var property in entry.Properties)
        {
            var name = property.Metadata.Name;
            if (AuditPolicy.IsExcluded(name) || property.Metadata.IsPrimaryKey())
            {
                continue;
            }

            values[name] = AuditPolicy.IsMasked(type, name)
                ? AuditPolicy.Mask
                : original ? property.OriginalValue : property.CurrentValue;
        }

        return new() { ["values"] = values };
    }

    private void WritePending(DbContext? context)
    {
        var rows = BuildRows(context);
        if (rows is null)
        {
            return;
        }

        _writingAuditRows = true;
        try
        {
            context!.AddRange(rows);
            context.SaveChanges();
        }
        finally
        {
            _writingAuditRows = false;
        }
    }

    private async Task WritePendingAsync(DbContext? context, CancellationToken cancellationToken)
    {
        var rows = BuildRows(context);
        if (rows is null)
        {
            return;
        }

        _writingAuditRows = true;
        try
        {
            context!.AddRange(rows);
            await context.SaveChangesAsync(cancellationToken);
        }
        finally
        {
            _writingAuditRows = false;
        }
    }

    private List<AuditLogEntry>? BuildRows(DbContext? context)
    {
        if (context is null || _writingAuditRows || _pending.Count == 0)
        {
            return null;
        }

        var atUtc = DateTime.UtcNow;
        var userId = actor.UserId;
        var rows = new List<AuditLogEntry>(_pending.Count);
        foreach (var pending in _pending)
        {
            // Creates are snapshotted after the save so generated ids are final.
            var diff = pending.Diff ?? Snapshot(pending.Entry, original: false);
            rows.Add(new AuditLogEntry
            {
                AdminUserId = userId,
                Action = pending.Action,
                Entity = pending.Entry.Metadata.ClrType.Name,
                EntityId = (long)pending.Entry.Property("Id").CurrentValue!,
                DiffJson = JsonSerializer.Serialize(diff, DiffSerializerOptions),
                AtUtc = atUtc,
            });
        }

        _pending.Clear();
        return rows;
    }

    private sealed record PendingAudit(
        EntityEntry Entry, AuditAction Action, Dictionary<string, object?>? Diff);
}
