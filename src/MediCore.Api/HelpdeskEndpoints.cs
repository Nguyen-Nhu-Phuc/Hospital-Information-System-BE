using System.Security.Claims;
using MediCore.Application.Helpdesk;
using MediCore.Contracts;
using MediCore.Infrastructure;
using Microsoft.EntityFrameworkCore;

namespace MediCore.Api;

public static class HelpdeskEndpoints
{
    public static void MapHelpdeskEndpoints(this RouteGroupBuilder api)
    {
        var tickets = api.MapGroup("/support-tickets").RequireAuthorization("helpdesk.read");
        tickets.MapGet("/", async (int? page, int? size, ClaimsPrincipal principal, MediCoreDbContext db, CancellationToken ct) =>
        {
            if (page is < 1 || size is < 1 or > 100) throw new ArgumentException("Invalid pagination.");
            var actor = Actor(principal); var wide = await CanManage(actor, db, ct);
            var number = page ?? 1; var count = size ?? 20;
            var query = db.SupportTickets.AsNoTracking().Where(x => wide || x.RequesterId == actor).OrderByDescending(x => x.CreatedAt);
            var items = await query.Skip((number - 1) * count).Take(count).Select(x => new { x.Id, x.Category, x.Title, x.Priority, x.Status, x.RequesterId, x.AssignedToId, x.CreatedAt, x.ResolvedAt }).ToListAsync(ct);
            return Results.Ok(new Page<object>(items.Select(x => (object)x).ToList(), number, count, await query.CountAsync(ct)));
        });
        tickets.MapPost("/", async (SupportTicketCreateRequest request, ClaimsPrincipal principal, HelpdeskService service, CancellationToken ct) =>
        {
            var id = await service.CreateAsync(request, Actor(principal), ct);
            return Results.Created($"/api/v1/support-tickets/{id}", new { Id = id });
        }).RequireAuthorization("helpdesk.create");
        tickets.MapGet("/{id:guid}", async (Guid id, ClaimsPrincipal principal, MediCoreDbContext db, CancellationToken ct) =>
        {
            var actor = Actor(principal); var wide = await CanManage(actor, db, ct);
            var ticket = await db.SupportTickets.AsNoTracking().Where(x => x.Id == id && (wide || x.RequesterId == actor)).Select(x => new { x.Id, x.Category, x.Title, x.Description, x.Priority, x.Status, x.RequesterId, x.AssignedToId, x.Resolution, x.CreatedAt, x.ResolvedAt }).SingleOrDefaultAsync(ct);
            if (ticket is null) return Results.NotFound();
            var comments = await db.TicketComments.AsNoTracking().Where(x => x.TicketId == id).OrderBy(x => x.CreatedAt).Select(x => new { x.Id, x.AuthorId, x.Text, x.CreatedAt }).ToListAsync(ct);
            return Results.Ok(new { Ticket = ticket, Comments = comments });
        });
        tickets.MapPost("/{id:guid}/assign", async (Guid id, TicketAssignRequest request, ClaimsPrincipal principal, HelpdeskService service, CancellationToken ct) => { await service.AssignAsync(id, request.StaffId, Actor(principal), ct); return Results.NoContent(); }).RequireAuthorization("helpdesk.manage");
        tickets.MapPost("/{id:guid}/start", async (Guid id, ClaimsPrincipal principal, HelpdeskService service, CancellationToken ct) => { await service.StartAsync(id, Actor(principal), ct); return Results.NoContent(); }).RequireAuthorization("helpdesk.manage");
        tickets.MapPost("/{id:guid}/resolve", async (Guid id, TicketResolveRequest request, ClaimsPrincipal principal, HelpdeskService service, CancellationToken ct) => { await service.ResolveAsync(id, request.Resolution, Actor(principal), ct); return Results.NoContent(); }).RequireAuthorization("helpdesk.manage");
        tickets.MapPost("/{id:guid}/close", async (Guid id, ClaimsPrincipal principal, HelpdeskService service, CancellationToken ct) => { await service.CloseAsync(id, Actor(principal), ct); return Results.NoContent(); });
        tickets.MapPost("/{id:guid}/reopen", async (Guid id, ClaimsPrincipal principal, HelpdeskService service, CancellationToken ct) => { await service.ReopenAsync(id, Actor(principal), ct); return Results.NoContent(); });
        tickets.MapPost("/{id:guid}/comments", async (Guid id, TicketCommentRequest request, ClaimsPrincipal principal, HelpdeskService service, CancellationToken ct) =>
        {
            var commentId = await service.CommentAsync(id, request.Text, Actor(principal), ct);
            return Results.Created($"/api/v1/support-tickets/{id}/comments/{commentId}", new { Id = commentId });
        });
        tickets.MapGet("/statistics", async (MediCoreDbContext db, CancellationToken ct) => Results.Ok(await db.SupportTickets.AsNoTracking().GroupBy(x => x.Status).Select(x => new { Status = x.Key, Count = x.Count() }).ToListAsync(ct))).RequireAuthorization("helpdesk.manage");
    }
    private static Guid Actor(ClaimsPrincipal principal) => Guid.TryParse(principal.FindFirstValue(ClaimTypes.NameIdentifier), out var id) ? id : throw new ArgumentException("Invalid actor.");
    private static Task<bool> CanManage(Guid actor, MediCoreDbContext db, CancellationToken ct) =>
        (from grant in db.UserRoles join role in db.Roles on grant.RoleId equals role.Id where grant.UserId == actor && (role.Name == "ITSupport" || role.Name == "SuperAdmin") select role.Id).AnyAsync(ct);
}
