using System.Security.Claims;
using MediCore.Contracts;
using MediCore.Infrastructure;
using Microsoft.EntityFrameworkCore;

namespace MediCore.Api;

public static class NotificationEndpoints
{
    public static void MapNotificationEndpoints(this RouteGroupBuilder api)
    {
        var notifications = api.MapGroup("/notifications").RequireAuthorization("notifications.read");
        notifications.MapGet("/", async (int? page, int? size, bool? unread, string? kind, ClaimsPrincipal principal, MediCoreDbContext db, CancellationToken ct) =>
        {
            if (page is < 1 || size is < 1 or > 100 || kind?.Length > 60) throw new ArgumentException("Invalid notification filter.");
            var number = page ?? 1; var count = size ?? 20; var actor = Actor(principal); var filterKind = kind?.Trim();
            var query = db.UserNotifications.AsNoTracking().Where(x => x.UserId == actor && (unread == null || (x.ReadAt == null) == unread) && (filterKind == null || x.Kind == filterKind)).OrderByDescending(x => x.CreatedAt);
            var items = await query.Skip((number - 1) * count).Take(count).Select(x => new { x.Id, x.Kind, x.ResourceType, x.ResourceId, x.CreatedAt, x.ReadAt }).ToListAsync(ct);
            return Results.Ok(new Page<object>(items.Select(x => (object)x).ToList(), number, count, await query.CountAsync(ct)));
        });
        notifications.MapGet("/unread-count", async (ClaimsPrincipal principal, MediCoreDbContext db, CancellationToken ct) => Results.Ok(new { Count = await db.UserNotifications.AsNoTracking().CountAsync(x => x.UserId == Actor(principal) && x.ReadAt == null, ct) }));
        notifications.MapPost("/{id:guid}/read", async (Guid id, ClaimsPrincipal principal, MediCoreDbContext db, CancellationToken ct) =>
        {
            var item = await db.UserNotifications.SingleOrDefaultAsync(x => x.Id == id && x.UserId == Actor(principal), ct);
            if (item is null) return Results.NotFound();
            item.MarkRead(); await db.SaveChangesAsync(ct); return Results.NoContent();
        });
        notifications.MapPost("/read-all", async (ClaimsPrincipal principal, MediCoreDbContext db, CancellationToken ct) =>
        {
            var actor = Actor(principal);
            var items = await db.UserNotifications.Where(x => x.UserId == actor && x.ReadAt == null).ToListAsync(ct);
            foreach (var item in items) item.MarkRead();
            await db.SaveChangesAsync(ct);
            return Results.Ok(new { Count = items.Count });
        });
    }
    private static Guid Actor(ClaimsPrincipal principal) => Guid.TryParse(principal.FindFirstValue(ClaimTypes.NameIdentifier), out var id) ? id : throw new ArgumentException("Invalid actor.");
}
