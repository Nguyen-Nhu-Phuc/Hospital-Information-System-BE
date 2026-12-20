using System.Security.Claims;
using MediCore.Application.Radiology;
using MediCore.Contracts;
using MediCore.Infrastructure;
using Microsoft.EntityFrameworkCore;

namespace MediCore.Api;

public static class RadiologyEndpoints
{
    public static void MapRadiologyEndpoints(this RouteGroupBuilder api)
    {
        var services = api.MapGroup("/imaging-services").RequireAuthorization("radiology.read");
        services.MapGet("/", async (MediCoreDbContext db, CancellationToken ct) => Results.Ok(await db.ImagingServices.AsNoTracking().Where(x => x.IsActive).OrderBy(x => x.Code).Take(100).Select(x => new { x.Id, x.Code, x.Name, x.Category, x.BillingServiceId }).ToListAsync(ct)));
        services.MapPost("/", async (ImagingServiceCreateRequest request, RadiologyService service, CancellationToken ct) =>
        {
            var id = await service.CreateServiceAsync(request, ct);
            return Results.Created($"/api/v1/imaging-services/{id}", new { Id = id });
        }).RequireAuthorization("radiology.catalog.write");
        var orders = api.MapGroup("/imaging-orders").RequireAuthorization("radiology.read");
        orders.MapPost("/", async (ImagingOrderCreateRequest request, ClaimsPrincipal principal, RadiologyService service, CancellationToken ct) =>
        {
            var id = await service.OrderAsync(request, Actor(principal), ct);
            return Results.Created($"/api/v1/imaging-orders/{id}", new { Id = id });
        }).RequireAuthorization("radiology.order");
        orders.MapGet("/{id:guid}", async (Guid id, ClaimsPrincipal principal, HttpContext http, MediCoreDbContext db, CancellationToken ct) =>
        {
            var order = await db.ImagingOrders.AsNoTracking().Where(x => x.Id == id).Select(x => new { x.Id, x.EncounterId, x.OrderedBy, x.Status, x.OrderedAt, x.ScheduledAt, x.CompletedAt }).SingleOrDefaultAsync(ct);
            if (order is null || !await CanRead(order.EncounterId, principal, db, ct)) return Results.NotFound();
            var items = await db.ImagingOrderItems.AsNoTracking().Where(x => x.ImagingOrderId == id).Select(x => new { x.Id, x.ImagingServiceId }).ToListAsync(ct);
            var report = await db.ImagingReports.AsNoTracking().Where(x => x.ImagingOrderId == id).Select(x => new { x.Id, x.Findings, x.Conclusion, x.AuthorId, x.CreatedAt, x.VerifiedBy, x.VerifiedAt }).SingleOrDefaultAsync(ct);
            db.AuditLogs.Add(new AuditLog { ActorId = Actor(principal), Action = "Read", ResourceType = "ImagingOrder", ResourceId = id.ToString(), Outcome = "Success", CorrelationId = http.TraceIdentifier });
            await db.SaveChangesAsync(ct);
            return Results.Ok(new { Order = order, Items = items, Report = report });
        });
        orders.MapPost("/{id:guid}/schedule", async (Guid id, ImagingScheduleRequest request, ClaimsPrincipal principal, RadiologyService service, CancellationToken ct) => { await service.ScheduleAsync(id, request.ScheduledAt, Actor(principal), ct); return Results.NoContent(); }).RequireAuthorization("radiology.process");
        orders.MapPost("/{id:guid}/start", async (Guid id, ClaimsPrincipal principal, RadiologyService service, CancellationToken ct) => { await service.StartAsync(id, Actor(principal), ct); return Results.NoContent(); }).RequireAuthorization("radiology.process");
        orders.MapPost("/{id:guid}/report", async (Guid id, ImagingReportRequest request, ClaimsPrincipal principal, RadiologyService service, CancellationToken ct) =>
        {
            var reportId = await service.EnterReportAsync(id, request, Actor(principal), ct);
            return Results.Created($"/api/v1/imaging-orders/{id}/report/{reportId}", new { Id = reportId });
        }).RequireAuthorization("radiology.process");
        orders.MapPost("/{id:guid}/verify", async (Guid id, ClaimsPrincipal principal, RadiologyService service, CancellationToken ct) => { await service.VerifyAsync(id, Actor(principal), ct); return Results.NoContent(); }).RequireAuthorization("radiology.verify");
        orders.MapPost("/{id:guid}/complete", async (Guid id, ClaimsPrincipal principal, RadiologyService service, CancellationToken ct) => { await service.CompleteAsync(id, Actor(principal), ct); return Results.NoContent(); }).RequireAuthorization("radiology.process");
        orders.MapPost("/{id:guid}/amend", async (Guid id, ImagingAmendmentRequest request, ClaimsPrincipal principal, RadiologyService service, CancellationToken ct) => Results.Ok(new { VersionNumber = await service.AmendAsync(id, request, Actor(principal), ct) })).RequireAuthorization("radiology.verify");
        orders.MapGet("/{id:guid}/amendments", async (Guid id, ClaimsPrincipal principal, MediCoreDbContext db, CancellationToken ct) =>
        {
            var order = await db.ImagingOrders.AsNoTracking().Where(x => x.Id == id).Select(x => new { x.EncounterId }).SingleOrDefaultAsync(ct);
            if (order is null || !await CanRead(order.EncounterId, principal, db, ct)) return Results.NotFound();
            var reportId = await db.ImagingReports.AsNoTracking().Where(x => x.ImagingOrderId == id).Select(x => x.Id).SingleOrDefaultAsync(ct);
            return Results.Ok(await db.ImagingReportAmendments.AsNoTracking().Where(x => x.ImagingReportId == reportId).OrderBy(x => x.VersionNumber).Select(x => new { x.Id, x.VersionNumber, x.Findings, x.Conclusion, x.Reason, x.AuthorId, x.CreatedAt }).ToListAsync(ct));
        });
        orders.MapPost("/{id:guid}/attachments", async (Guid id, ImagingAttachmentRequest request, ClaimsPrincipal principal, RadiologyService service, CancellationToken ct) =>
        {
            var attachmentId = await service.UploadAsync(id, request, Actor(principal), ct);
            return Results.Created($"/api/v1/imaging-orders/{id}/attachments/{attachmentId}", new { Id = attachmentId });
        }).RequireAuthorization("radiology.process");
        orders.MapGet("/{id:guid}/attachments/{attachmentId:guid}", async (Guid id, Guid attachmentId, ClaimsPrincipal principal, HttpContext http, MediCoreDbContext db, CancellationToken ct) =>
        {
            var order = await db.ImagingOrders.AsNoTracking().Where(x => x.Id == id).Select(x => new { x.EncounterId }).SingleOrDefaultAsync(ct);
            if (order is null || !await CanRead(order.EncounterId, principal, db, ct)) return Results.NotFound();
            var attachment = await db.ImagingAttachments.AsNoTracking().Where(x => x.Id == attachmentId && x.ImagingOrderId == id).Select(x => new { x.FileName, x.ContentType, x.Content }).SingleOrDefaultAsync(ct);
            if (attachment is null) return Results.NotFound();
            db.AuditLogs.Add(new AuditLog { ActorId = Actor(principal), Action = "Download", ResourceType = "ImagingAttachment", ResourceId = attachmentId.ToString(), Outcome = "Success", CorrelationId = http.TraceIdentifier });
            await db.SaveChangesAsync(ct);
            http.Response.Headers.XContentTypeOptions = "nosniff";
            return Results.File(attachment.Content, attachment.ContentType, attachment.FileName);
        });
    }
    private static Guid Actor(ClaimsPrincipal principal) => Guid.TryParse(principal.FindFirstValue(ClaimTypes.NameIdentifier), out var id) ? id : throw new ArgumentException("Invalid actor.");
    private static async Task<bool> CanRead(Guid encounterId, ClaimsPrincipal principal, MediCoreDbContext db, CancellationToken ct)
    {
        var actor = Actor(principal);
        var roles = await (from grant in db.UserRoles join role in db.Roles on grant.RoleId equals role.Id where grant.UserId == actor select role.Name).ToListAsync(ct);
        if (roles.Contains("SuperAdmin")) return true;
        if (roles.Contains("Radiologist") && await (from encounter in db.Encounters join user in db.Users on encounter.DepartmentId equals user.DepartmentId where encounter.Id == encounterId && user.Id == actor && user.IsActive select encounter.Id).AnyAsync(ct)) return true;
        return roles.Contains("Doctor") && await db.Encounters.AnyAsync(e => e.Id == encounterId && e.DoctorProfileId != null && db.DoctorProfiles.Any(d => d.Id == e.DoctorProfileId && db.Employees.Any(staff => staff.Id == d.EmployeeId && staff.UserId == actor && staff.IsActive)), ct);
    }
}
