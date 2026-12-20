using System.Security.Claims;
using MediCore.Application.Pharmacy;
using MediCore.Contracts;
using MediCore.Infrastructure;
using Microsoft.EntityFrameworkCore;

namespace MediCore.Api;

public static class PharmacyEndpoints
{
    public static void MapPharmacyEndpoints(this RouteGroupBuilder api)
    {
        var medicines = api.MapGroup("/medicines").RequireAuthorization("pharmacy.read");
        medicines.MapGet("/", async (int? page, int? size, string? search, MediCoreDbContext db, CancellationToken ct) =>
        {
            if (page is < 1 || size is < 1 or > 100 || search?.Length > 100) throw new ArgumentException("Invalid page, size or search term.");
            var number = page ?? 1; var count = size ?? 20; var term = search?.Trim();
            var query = db.Medicines.AsNoTracking().Where(x => term == null || x.Code.Contains(term) || x.Name.Contains(term)).OrderBy(x => x.Code);
            var items = await query.Skip((number - 1) * count).Take(count).Select(x => new { x.Id, x.Code, x.Name, x.Unit, x.Category, x.ReorderLevel, x.IsActive }).ToListAsync(ct);
            return Results.Ok(new Page<object>(items.Select(x => (object)x).ToList(), number, count, await query.CountAsync(ct)));
        });
        medicines.MapPost("/", async (MedicineCreateRequest request, PharmacyService service, CancellationToken ct) =>
        {
            var id = await service.CreateMedicineAsync(request, ct);
            return Results.Created($"/api/v1/medicines/{id}", new { Id = id });
        }).RequireAuthorization("pharmacy.catalog.write");
        medicines.MapGet("/{id:guid}", async (Guid id, MediCoreDbContext db, CancellationToken ct) =>
            await db.Medicines.AsNoTracking().Where(x => x.Id == id).Select(x => new { x.Id, x.Code, x.Name, x.Unit, x.Category, x.ReorderLevel, x.IsActive }).SingleOrDefaultAsync(ct) is { } item ? Results.Ok(item) : Results.NotFound());
        medicines.MapPost("/{id:guid}/prices", async (Guid id, MedicinePriceRequest request, PharmacyService service, CancellationToken ct) =>
        {
            var priceId = await service.AddMedicinePriceAsync(id, request, ct);
            return Results.Created($"/api/v1/medicines/{id}/prices/{priceId}", new { Id = priceId });
        }).RequireAuthorization("pharmacy.catalog.write");
        medicines.MapGet("/{id:guid}/prices", async (Guid id, MediCoreDbContext db, CancellationToken ct) =>
        {
            if (!await db.Medicines.AnyAsync(x => x.Id == id, ct)) return Results.NotFound();
            return Results.Ok(await db.MedicinePrices.AsNoTracking().Where(x => x.MedicineId == id).OrderByDescending(x => x.EffectiveFrom).Select(x => new { x.Id, x.Amount, x.EffectiveFrom, x.EffectiveTo }).ToListAsync(ct));
        });

        var batches = api.MapGroup("/medicine-batches").RequireAuthorization("pharmacy.read");
        batches.MapPost("/", async (BatchCreateRequest request, PharmacyService service, CancellationToken ct) =>
        {
            var id = await service.CreateBatchAsync(request, ct);
            return Results.Created($"/api/v1/medicine-batches/{id}", new { Id = id });
        }).RequireAuthorization("pharmacy.stock.write");
        batches.MapPost("/{id:guid}/stock", async (Guid id, StockChangeRequest request, ClaimsPrincipal principal, PharmacyService service, CancellationToken ct) =>
            Results.Ok(new { QuantityOnHand = await service.ChangeStockAsync(id, request.Quantity, request.Reference, Actor(principal), ct) })).RequireAuthorization("pharmacy.stock.write");
        batches.MapGet("/{id:guid}", async (Guid id, MediCoreDbContext db, CancellationToken ct) =>
            await db.MedicineBatches.AsNoTracking().Where(x => x.Id == id).Select(x => new { x.Id, x.MedicineId, x.BatchNumber, x.ExpiresOn, x.QuantityOnHand }).SingleOrDefaultAsync(ct) is { } item ? Results.Ok(item) : Results.NotFound());

        var inventory = api.MapGroup("/inventory").RequireAuthorization("pharmacy.read");
        inventory.MapGet("/stock", async (MediCoreDbContext db, CancellationToken ct) =>
        {
            var today = DateOnly.FromDateTime(DateTime.UtcNow);
            return Results.Ok(await db.Medicines.AsNoTracking().OrderBy(x => x.Code).Take(100).Select(x => new { x.Id, x.Code, x.Name, QuantityOnHand = db.MedicineBatches.Where(b => b.MedicineId == x.Id && b.ExpiresOn > today).Sum(b => (int?)b.QuantityOnHand) ?? 0, x.ReorderLevel }).ToListAsync(ct));
        });
        inventory.MapGet("/movements", async (Guid? batchId, MediCoreDbContext db, CancellationToken ct) => Results.Ok(await db.InventoryMovements.AsNoTracking().Where(x => batchId == null || x.BatchId == batchId).OrderByDescending(x => x.OccurredAt).Take(100).Select(x => new { x.Id, x.BatchId, x.Kind, x.QuantityDelta, x.Reference, x.OccurredAt }).ToListAsync(ct)));

        var prescriptions = api.MapGroup("/prescriptions").RequireAuthorization("pharmacy.read");
        prescriptions.MapPost("/", async (PrescriptionCreateRequest request, ClaimsPrincipal principal, PharmacyService service, CancellationToken ct) =>
        {
            var id = await service.CreatePrescriptionAsync(request, Actor(principal), ct);
            return Results.Created($"/api/v1/prescriptions/{id}", new { Id = id });
        }).RequireAuthorization("pharmacy.prescribe");
        prescriptions.MapGet("/{id:guid}", async (Guid id, ClaimsPrincipal principal, MediCoreDbContext db, CancellationToken ct) =>
        {
            var actor = Actor(principal);
            var roleNames = await (from grant in db.UserRoles join role in db.Roles on grant.RoleId equals role.Id where grant.UserId == actor select role.Name).ToListAsync(ct);
            var prescription = await db.Prescriptions.AsNoTracking().Where(x => x.Id == id).Select(x => new { x.Id, x.EncounterId, x.DoctorId, x.Status, x.CreatedAt, x.SignedAt }).SingleOrDefaultAsync(ct);
            if (prescription is null) return Results.NotFound();
            if (!roleNames.Any(x => x is "SuperAdmin" or "Pharmacist" or "HospitalManager") && prescription.DoctorId != actor) return Results.NotFound();
            var items = await db.PrescriptionItems.AsNoTracking().Where(x => x.PrescriptionId == id).Select(x => new { x.Id, x.MedicineId, x.Dose, x.Route, x.Frequency, x.DurationDays, x.Quantity, x.DispensedQuantity }).ToListAsync(ct);
            return Results.Ok(new { Prescription = prescription, Items = items });
        });
        prescriptions.MapPost("/{id:guid}/sign", async (Guid id, ClaimsPrincipal principal, PharmacyService service, CancellationToken ct) => { await service.SignAsync(id, Actor(principal), ct); return Results.NoContent(); }).RequireAuthorization("pharmacy.prescribe");
        prescriptions.MapPost("/{id:guid}/cancel", async (Guid id, PrescriptionCancelRequest request, ClaimsPrincipal principal, PharmacyService service, CancellationToken ct) =>
        {
            var cancellationId = await service.CancelAsync(id, request, Actor(principal), ct);
            return Results.Ok(new { Id = cancellationId });
        }).RequireAuthorization("pharmacy.prescribe");
        prescriptions.MapPost("/{id:guid}/items/{itemId:guid}/amend", async (Guid id, Guid itemId, PrescriptionAmendRequest request, ClaimsPrincipal principal, PharmacyService service, CancellationToken ct) =>
        {
            var amendmentId = await service.AmendQuantityAsync(id, itemId, request, Actor(principal), ct);
            return Results.Ok(new { Id = amendmentId });
        }).RequireAuthorization("pharmacy.prescribe");
        prescriptions.MapGet("/{id:guid}/items/{itemId:guid}/amendments", async (Guid id, Guid itemId, ClaimsPrincipal principal, MediCoreDbContext db, CancellationToken ct) =>
        {
            if (!await db.Prescriptions.AnyAsync(x => x.Id == id && x.DoctorId == Actor(principal), ct)) return Results.NotFound();
            if (!await db.PrescriptionItems.AnyAsync(x => x.Id == itemId && x.PrescriptionId == id, ct)) return Results.NotFound();
            return Results.Ok(await db.PrescriptionAmendments.AsNoTracking().Where(x => x.PrescriptionItemId == itemId).OrderBy(x => x.AmendedAt).Select(x => new { x.Id, x.PreviousQuantity, x.NewQuantity, x.Reason, x.AmendedAt }).ToListAsync(ct));
        }).RequireAuthorization("pharmacy.prescribe");
        prescriptions.MapPost("/{id:guid}/dispense", async (Guid id, DispenseRequest request, ClaimsPrincipal principal, PharmacyService service, CancellationToken ct) =>
            Results.Ok(new { Quantity = await service.DispenseAsync(id, request, Actor(principal), ct) })).RequireAuthorization("pharmacy.dispense");
        prescriptions.MapGet("/{id:guid}/dispensations", async (Guid id, MediCoreDbContext db, CancellationToken ct) =>
        {
            if (!await db.Prescriptions.AnyAsync(x => x.Id == id, ct)) return Results.NotFound();
            return Results.Ok(await db.DispensingRecords.AsNoTracking().Where(x => x.PrescriptionId == id).OrderBy(x => x.DispensedAt).Select(x => new { x.Id, x.PrescriptionItemId, x.BatchId, x.Quantity, x.DispensedAt, Reversed = db.DispensingReversals.Any(r => r.DispensingRecordId == x.Id) }).ToListAsync(ct));
        }).RequireAuthorization("pharmacy.dispense");
        api.MapPost("/dispensing-records/{id:guid}/reverse", async (Guid id, DispenseReversalRequest request, ClaimsPrincipal principal, PharmacyService service, CancellationToken ct) =>
        {
            var reversalId = await service.ReverseAsync(id, request.Reason, Actor(principal), ct);
            return Results.Created($"/api/v1/dispensing-reversals/{reversalId}", new { Id = reversalId });
        }).RequireAuthorization("pharmacy.dispense");
    }
    private static Guid Actor(ClaimsPrincipal principal) => Guid.TryParse(principal.FindFirstValue(ClaimTypes.NameIdentifier), out var id) ? id : throw new ArgumentException("Invalid actor.");
}
