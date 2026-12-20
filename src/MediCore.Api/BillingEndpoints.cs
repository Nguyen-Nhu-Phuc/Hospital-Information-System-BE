using System.Security.Claims;
using MediCore.Application.Billing;
using MediCore.Contracts;
using MediCore.Infrastructure;
using Microsoft.EntityFrameworkCore;

namespace MediCore.Api;

public static class BillingEndpoints
{
    public static void MapBillingEndpoints(this RouteGroupBuilder api)
    {
        var invoices = api.MapGroup("/invoices").RequireAuthorization("billing.read");
        invoices.MapPost("/", async (InvoiceCreateRequest request, ClaimsPrincipal principal, MediCoreDbContext db, BillingService service, CancellationToken ct) =>
        {
            if (!await CanAccessEncounter(request.EncounterId, principal, db, true, ct)) return Results.NotFound();
            var id = await service.CreateInvoiceAsync(request, ct);
            return Results.Created($"/api/v1/invoices/{id}", new { Id = id });
        }).RequireAuthorization("billing.write");
        invoices.MapGet("/{id:guid}", async (Guid id, ClaimsPrincipal principal, MediCoreDbContext db, CancellationToken ct) =>
        {
            if (!await CanAccessInvoice(id, principal, db, false, ct)) return Results.NotFound();
            var invoice = await db.Invoices.AsNoTracking().Where(x => x.Id == id).Select(x => new { x.Id, x.EncounterId, x.Total, x.Paid, x.Refunded, Outstanding = x.Total - x.Paid + x.Refunded, x.Status, x.CreatedAt }).SingleOrDefaultAsync(ct);
            if (invoice is null) return Results.NotFound();
            var items = await db.InvoiceItems.AsNoTracking().Where(x => x.InvoiceId == id).Select(x => new { x.Id, x.ServiceId, x.Description, x.Quantity, x.UnitPrice }).ToListAsync(ct);
            var medicineItems = await db.InvoiceMedicineItems.AsNoTracking().Where(x => x.InvoiceId == id).Select(x => new { x.Id, x.PrescriptionItemId, x.MedicineId, x.Description, x.Quantity, x.UnitPrice }).ToListAsync(ct);
            return Results.Ok(new { Invoice = invoice, Items = items, MedicineItems = medicineItems });
        });
        invoices.MapPost("/{id:guid}/payments", async (Guid id, PaymentRequest request, ClaimsPrincipal principal, MediCoreDbContext db, BillingService service, CancellationToken ct) =>
        {
            if (!await CanAccessInvoice(id, principal, db, true, ct)) return Results.NotFound();
            var paymentId = await service.PayAsync(id, request, Actor(principal), ct);
            return Results.Ok(new { Id = paymentId });
        }).RequireAuthorization("billing.write");
        invoices.MapPost("/{id:guid}/refunds", async (Guid id, RefundRequest request, ClaimsPrincipal principal, MediCoreDbContext db, BillingService service, CancellationToken ct) =>
        {
            if (!await CanAccessInvoice(id, principal, db, true, ct)) return Results.NotFound();
            var refundId = await service.RefundAsync(id, request, Actor(principal), ct);
            return Results.Ok(new { Id = refundId });
        }).RequireAuthorization("billing.write");
        invoices.MapPost("/{id:guid}/adjustments", async (Guid id, InvoiceAdjustmentRequest request, ClaimsPrincipal principal, MediCoreDbContext db, BillingService service, CancellationToken ct) =>
        {
            if (!await CanAccessInvoice(id, principal, db, true, ct)) return Results.NotFound();
            var adjustmentId = await service.AdjustAsync(id, request, Actor(principal), ct);
            return Results.Ok(new { Id = adjustmentId });
        }).RequireAuthorization("billing.write");
        api.MapPost("/payments/{id:guid}/reverse", async (Guid id, PaymentReversalRequest request, ClaimsPrincipal principal, MediCoreDbContext db, BillingService service, CancellationToken ct) =>
        {
            var invoiceId = await db.Payments.Where(x => x.Id == id).Select(x => x.InvoiceId).SingleOrDefaultAsync(ct);
            if (invoiceId == Guid.Empty || !await CanAccessInvoice(invoiceId, principal, db, true, ct)) return Results.NotFound();
            var refundId = await service.ReversePaymentAsync(id, request, Actor(principal), ct);
            return Results.Ok(new { Id = refundId });
        }).RequireAuthorization("billing.write");
        invoices.MapPost("/{id:guid}/void", async (Guid id, ClaimsPrincipal principal, MediCoreDbContext db, BillingService service, CancellationToken ct) => { if (!await CanAccessInvoice(id, principal, db, true, ct)) return Results.NotFound(); await service.VoidAsync(id, ct); return Results.NoContent(); }).RequireAuthorization("billing.write");
        invoices.MapGet("/{id:guid}/transactions", async (Guid id, ClaimsPrincipal principal, MediCoreDbContext db, CancellationToken ct) =>
        {
            if (!await CanAccessInvoice(id, principal, db, false, ct)) return Results.NotFound();
            var payments = await db.Payments.AsNoTracking().Where(x => x.InvoiceId == id).OrderBy(x => x.PaidAt).Select(x => new { x.Id, x.Amount, x.Method, x.PaidAt }).ToListAsync(ct);
            var refunds = await db.Refunds.AsNoTracking().Where(x => x.InvoiceId == id).OrderBy(x => x.RefundedAt).Select(x => new { x.Id, x.PaymentId, x.Amount, x.Reason, x.RefundedAt }).ToListAsync(ct);
            var adjustments = await db.InvoiceAdjustments.AsNoTracking().Where(x => x.InvoiceId == id).OrderBy(x => x.CreatedAt).Select(x => new { x.Id, x.Kind, x.Amount, x.Reason, x.ServiceItemId, x.MedicineItemId, x.CreatedAt }).ToListAsync(ct);
            return Results.Ok(new { Payments = payments, Refunds = refunds, Adjustments = adjustments });
        });
    }
    private static Guid Actor(ClaimsPrincipal principal) => Guid.TryParse(principal.FindFirstValue(ClaimTypes.NameIdentifier), out var id) ? id : throw new ArgumentException("Invalid actor.");
    private static async Task<bool> CanAccessInvoice(Guid invoiceId, ClaimsPrincipal principal, MediCoreDbContext db, bool write, CancellationToken ct)
    {
        var encounterId = await db.Invoices.AsNoTracking().Where(x => x.Id == invoiceId).Select(x => x.EncounterId).SingleOrDefaultAsync(ct);
        return encounterId != Guid.Empty && await CanAccessEncounter(encounterId, principal, db, write, ct);
    }
    private static async Task<bool> CanAccessEncounter(Guid encounterId, ClaimsPrincipal principal, MediCoreDbContext db, bool write, CancellationToken ct)
    {
        var actor = Actor(principal);
        var roles = await (from grant in db.UserRoles join role in db.Roles on grant.RoleId equals role.Id where grant.UserId == actor select role.Name).ToListAsync(ct);
        if (roles.Contains("SuperAdmin") || (!write && roles.Contains("HospitalManager"))) return await db.Encounters.AnyAsync(x => x.Id == encounterId, ct);
        if (!roles.Contains("Accountant")) return false;
        return await (from encounter in db.Encounters join user in db.Users on encounter.DepartmentId equals user.DepartmentId where encounter.Id == encounterId && user.Id == actor && user.IsActive select encounter.Id).AnyAsync(ct);
    }
}
