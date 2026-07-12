using Api.Domain;
using Api.Infrastructure;
using Api.Modules.Identity;
using Microsoft.EntityFrameworkCore;

namespace Api.Modules.Ops;

public record AuditEntryResponse(
    long Id,
    long? AdminUserId,
    string? AdminEmail,
    string Action,
    string Entity,
    long EntityId,
    string DiffJson,
    DateTime AtUtc);

public record AuditListResponse(
    int Total, int Page, int PageSize, IReadOnlyList<AuditEntryResponse> Items);

public static class AuditEndpoints
{
    private const int MaxPageSize = 200;

    public static IEndpointRouteBuilder MapAuditEndpoints(this IEndpointRouteBuilder app)
    {
        app.MapGroup("/api/v1/admin")
            .RequireAuthorization(AuthPolicies.Admin)
            .MapGet("/audit", ListEntries);

        return app;
    }

    private static async Task<IResult> ListEntries(
        AppDbContext db,
        CancellationToken cancellationToken,
        string? entity,
        long? entityId,
        string? action,
        DateTime? fromUtc,
        DateTime? toUtc,
        int page = 1,
        int pageSize = 50)
    {
        AuditAction? actionFilter = null;
        if (!string.IsNullOrWhiteSpace(action))
        {
            if (!Enum.TryParse<AuditAction>(action, ignoreCase: true, out var parsed))
            {
                return TypedResults.Problem(
                    title: "Unknown audit action.",
                    detail: $"'{action}' is not one of: {string.Join(", ", Enum.GetNames<AuditAction>())}.",
                    statusCode: StatusCodes.Status400BadRequest);
            }

            actionFilter = parsed;
        }

        page = Math.Max(page, 1);
        pageSize = Math.Clamp(pageSize, 1, MaxPageSize);

        var query = db.AuditLog.AsNoTracking();
        if (!string.IsNullOrWhiteSpace(entity))
        {
            query = query.Where(x => x.Entity == entity);
        }
        if (entityId is { } id)
        {
            query = query.Where(x => x.EntityId == id);
        }
        if (actionFilter is { } filtered)
        {
            query = query.Where(x => x.Action == filtered);
        }
        if (fromUtc is { } from)
        {
            query = query.Where(x => x.AtUtc >= DateTime.SpecifyKind(from, DateTimeKind.Utc));
        }
        if (toUtc is { } to)
        {
            query = query.Where(x => x.AtUtc <= DateTime.SpecifyKind(to, DateTimeKind.Utc));
        }

        var total = await query.CountAsync(cancellationToken);
        var rows = await query
            .OrderByDescending(x => x.AtUtc).ThenByDescending(x => x.Id)
            .Skip((page - 1) * pageSize)
            .Take(pageSize)
            .Select(x => new
            {
                x.Id,
                x.AdminUserId,
                AdminEmail = x.AdminUser != null ? x.AdminUser.Email : null,
                x.Action,
                x.Entity,
                x.EntityId,
                x.DiffJson,
                x.AtUtc,
            })
            .ToListAsync(cancellationToken);

        var items = rows
            .Select(x => new AuditEntryResponse(
                x.Id, x.AdminUserId, x.AdminEmail, x.Action.ToString(),
                x.Entity, x.EntityId, x.DiffJson, x.AtUtc))
            .ToList();

        return TypedResults.Ok(new AuditListResponse(total, page, pageSize, items));
    }
}
