using MediCore.Infrastructure;
using MediCore.Contracts;
using Microsoft.EntityFrameworkCore;

namespace MediCore.Api;

public static class AuditEndpoints
{
    public static void MapAuditEndpoints(this RouteGroupBuilder api)
    {
        api.MapGet("/audit-logs", async (int? page, int? size, string? resourceType, MediCoreDbContext db, CancellationToken ct) =>
        {
            if (page is < 1 || size is < 1 or > 100 || resourceType?.Length > 100) throw new ArgumentException("Invalid audit log filter.");
            var number = page ?? 1; var count = size ?? 20; var type = resourceType?.Trim();
            var query = db.AuditLogs.AsNoTracking().Where(x => type == null || x.ResourceType == type).OrderByDescending(x => x.OccurredAt);
            var items = await query.Skip((number - 1) * count).Take(count).Select(x => new { x.Id, x.ActorId, x.Action, x.ResourceType, x.ResourceId, x.Outcome, x.CorrelationId, x.OccurredAt }).ToListAsync(ct);
            return Results.Ok(new Page<object>(items.Select(x => (object)x).ToList(), number, count, await query.CountAsync(ct)));
        }).RequireAuthorization("audit.read");
    }
}
