using System.Security.Claims;
using MediCore.Application.Laboratory;
using MediCore.Contracts;
using MediCore.Infrastructure;
using Microsoft.EntityFrameworkCore;

namespace MediCore.Api;

public static class LabEndpoints
{
    public static void MapLabEndpoints(this RouteGroupBuilder api)
    {
        var tests = api.MapGroup("/lab-tests").RequireAuthorization("lab.read");
        tests.MapGet("/", async (MediCoreDbContext db, CancellationToken ct) => Results.Ok(await db.LabTests.AsNoTracking().Where(x => x.IsActive).OrderBy(x => x.Code).Take(100).Select(x => new { x.Id, x.Code, x.Name, x.Category, x.Unit, x.ReferenceText, x.BillingServiceId }).ToListAsync(ct)));
        tests.MapPost("/", async (LabTestCreateRequest request, LabService service, CancellationToken ct) =>
        {
            var id = await service.CreateTestAsync(request, ct);
            return Results.Created($"/api/v1/lab-tests/{id}", new { Id = id });
        }).RequireAuthorization("lab.catalog.write");

        var orders = api.MapGroup("/lab-orders").RequireAuthorization("lab.read");
        orders.MapPost("/", async (LabOrderCreateRequest request, ClaimsPrincipal principal, LabService service, CancellationToken ct) =>
        {
            var id = await service.OrderAsync(request, Actor(principal), ct);
            return Results.Created($"/api/v1/lab-orders/{id}", new { Id = id });
        }).RequireAuthorization("lab.order");
        orders.MapGet("/{id:guid}", async (Guid id, ClaimsPrincipal principal, HttpContext http, MediCoreDbContext db, CancellationToken ct) =>
        {
            var order = await db.LabOrders.AsNoTracking().Where(x => x.Id == id).Select(x => new { x.Id, x.EncounterId, x.OrderedBy, x.Status, x.OrderedAt, x.CompletedAt }).SingleOrDefaultAsync(ct);
            if (order is null || !await CanRead(order.EncounterId, principal, db, ct)) return Results.NotFound();
            var items = await db.LabOrderItems.AsNoTracking().Where(x => x.LabOrderId == id).Select(x => new { x.Id, x.LabTestId, x.SampleIdentifier, x.CollectedAt, x.ResultValue, x.ResultUnit, x.ReferenceText, x.EnteredAt, x.VerifiedAt }).ToListAsync(ct);
            db.AuditLogs.Add(new AuditLog { ActorId = Actor(principal), Action = "Read", ResourceType = "LabOrder", ResourceId = id.ToString(), Outcome = "Success", CorrelationId = http.TraceIdentifier });
            await db.SaveChangesAsync(ct);
            return Results.Ok(new { Order = order, Items = items });
        });
        orders.MapPost("/{id:guid}/items/{itemId:guid}/collect", async (Guid id, Guid itemId, LabSampleRequest request, ClaimsPrincipal principal, LabService service, CancellationToken ct) => { await service.CollectAsync(id, itemId, request.SampleIdentifier, Actor(principal), ct); return Results.NoContent(); }).RequireAuthorization("lab.process");
        orders.MapPost("/{id:guid}/process", async (Guid id, ClaimsPrincipal principal, LabService service, CancellationToken ct) => { await service.StartProcessingAsync(id, Actor(principal), ct); return Results.NoContent(); }).RequireAuthorization("lab.process");
        orders.MapPost("/{id:guid}/items/{itemId:guid}/result", async (Guid id, Guid itemId, LabResultRequest request, ClaimsPrincipal principal, LabService service, CancellationToken ct) => { await service.EnterResultAsync(id, itemId, request.Value, Actor(principal), ct); return Results.NoContent(); }).RequireAuthorization("lab.process");
        orders.MapPost("/{id:guid}/items/{itemId:guid}/verify", async (Guid id, Guid itemId, ClaimsPrincipal principal, LabService service, CancellationToken ct) => { await service.VerifyAsync(id, itemId, Actor(principal), ct); return Results.NoContent(); }).RequireAuthorization("lab.verify");
        orders.MapPost("/{id:guid}/complete", async (Guid id, ClaimsPrincipal principal, LabService service, CancellationToken ct) => { await service.CompleteAsync(id, Actor(principal), ct); return Results.NoContent(); }).RequireAuthorization("lab.process");
        orders.MapPost("/{id:guid}/items/{itemId:guid}/amend", async (Guid id, Guid itemId, LabAmendmentRequest request, ClaimsPrincipal principal, LabService service, CancellationToken ct) => Results.Ok(new { VersionNumber = await service.AmendAsync(id, itemId, request, Actor(principal), ct) })).RequireAuthorization("lab.verify");
        orders.MapGet("/{id:guid}/items/{itemId:guid}/amendments", async (Guid id, Guid itemId, ClaimsPrincipal principal, MediCoreDbContext db, CancellationToken ct) =>
        {
            var order = await db.LabOrders.AsNoTracking().Where(x => x.Id == id).Select(x => new { x.EncounterId }).SingleOrDefaultAsync(ct);
            if (order is null || !await CanRead(order.EncounterId, principal, db, ct) || !await db.LabOrderItems.AnyAsync(x => x.Id == itemId && x.LabOrderId == id, ct)) return Results.NotFound();
            return Results.Ok(await db.LabResultAmendments.AsNoTracking().Where(x => x.LabOrderItemId == itemId).OrderBy(x => x.VersionNumber).Select(x => new { x.Id, x.VersionNumber, x.PreviousValue, x.NewValue, x.Reason, x.AuthorId, x.CreatedAt }).ToListAsync(ct));
        });
    }
    private static Guid Actor(ClaimsPrincipal principal) => Guid.TryParse(principal.FindFirstValue(ClaimTypes.NameIdentifier), out var id) ? id : throw new ArgumentException("Invalid actor.");
    private static async Task<bool> CanRead(Guid encounterId, ClaimsPrincipal principal, MediCoreDbContext db, CancellationToken ct)
    {
        var actor = Actor(principal);
        var roles = await (from grant in db.UserRoles join role in db.Roles on grant.RoleId equals role.Id where grant.UserId == actor select role.Name).ToListAsync(ct);
        if (roles.Contains("SuperAdmin")) return true;
        if (roles.Contains("LabTechnician") && await (from encounter in db.Encounters join user in db.Users on encounter.DepartmentId equals user.DepartmentId where encounter.Id == encounterId && user.Id == actor && user.IsActive select encounter.Id).AnyAsync(ct)) return true;
        return roles.Contains("Doctor") && await db.Encounters.AnyAsync(e => e.Id == encounterId && e.DoctorProfileId != null && db.DoctorProfiles.Any(d => d.Id == e.DoctorProfileId && db.Employees.Any(staff => staff.Id == d.EmployeeId && staff.UserId == actor && staff.IsActive)), ct);
    }
}
