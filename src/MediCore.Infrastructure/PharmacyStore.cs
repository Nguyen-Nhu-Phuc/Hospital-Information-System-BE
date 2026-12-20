using System.Data;
using MediCore.Application;
using MediCore.Application.Pharmacy;
using MediCore.Domain.Pharmacy;
using MediCore.Domain.Visits;
using MediCore.Domain.Billing;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;

namespace MediCore.Infrastructure;

public sealed class PharmacyStore(MediCoreDbContext db) : IPharmacyStore
{
    public Task<Encounter?> EncounterAsync(Guid id, CancellationToken ct) => db.Encounters.SingleOrDefaultAsync(x => x.Id == id, ct);
    public Task<bool> DoctorAssignedAsync(Guid encounterId, Guid actorId, CancellationToken ct) =>
        db.Encounters.AnyAsync(x => x.Id == encounterId && x.DoctorProfileId != null && db.DoctorProfiles.Any(d => d.Id == x.DoctorProfileId && db.Employees.Any(e => e.Id == d.EmployeeId && e.UserId == actorId && e.IsActive)), ct);
    public Task<Medicine?> MedicineAsync(Guid id, CancellationToken ct) => db.Medicines.SingleOrDefaultAsync(x => x.Id == id, ct);
    public Task<MedicineBatch?> BatchAsync(Guid id, CancellationToken ct) => db.MedicineBatches.SingleOrDefaultAsync(x => x.Id == id, ct);
    public Task<Prescription?> PrescriptionAsync(Guid id, CancellationToken ct) => db.Prescriptions.SingleOrDefaultAsync(x => x.Id == id, ct);
    public Task<PrescriptionItem?> ItemAsync(Guid id, CancellationToken ct) => db.PrescriptionItems.SingleOrDefaultAsync(x => x.Id == id, ct);
    public async Task<IReadOnlyList<PrescriptionItem>> ItemsAsync(Guid prescriptionId, CancellationToken ct) => await db.PrescriptionItems.Where(x => x.PrescriptionId == prescriptionId).ToListAsync(ct);
    public async Task<IReadOnlyList<MedicineBatch>> AvailableBatchesAsync(Guid medicineId, CancellationToken ct) => await db.MedicineBatches.Where(x => x.MedicineId == medicineId && x.ExpiresOn > DateOnly.FromDateTime(DateTime.UtcNow) && x.QuantityOnHand > 0).OrderBy(x => x.ExpiresOn).ThenBy(x => x.BatchNumber).ToListAsync(ct);
    public Task<DispenseCommand?> DispenseCommandAsync(string key, CancellationToken ct) => db.DispenseCommands.SingleOrDefaultAsync(x => x.Key == key, ct);
    public Task<DispensingRecord?> DispensingRecordAsync(Guid id, CancellationToken ct) => db.DispensingRecords.SingleOrDefaultAsync(x => x.Id == id, ct);
    public Task<bool> ReversalExistsAsync(Guid dispensingRecordId, CancellationToken ct) => db.DispensingReversals.AnyAsync(x => x.DispensingRecordId == dispensingRecordId, ct);
    public Task<bool> MedicinePriceOverlapsAsync(Guid medicineId, DateTimeOffset from, DateTimeOffset? to, CancellationToken ct) => db.MedicinePrices.AnyAsync(x => x.MedicineId == medicineId && (to == null || x.EffectiveFrom < to) && (x.EffectiveTo == null || x.EffectiveTo > from), ct);
    public Task<bool> InvoiceExistsForEncounterAsync(Guid encounterId, CancellationToken ct) => db.Invoices.AnyAsync(x => x.EncounterId == encounterId, ct);
    public Task<int?> BilledQuantityAsync(Guid prescriptionItemId, CancellationToken ct) => (from charge in db.InvoiceMedicineItems join item in db.PrescriptionItems on charge.PrescriptionItemId equals item.Id where item.Id == prescriptionItemId select (int?)item.Quantity).SingleOrDefaultAsync(ct);
    public Task<PrescriptionCancellation?> CancellationByKeyAsync(string key, CancellationToken ct) => db.PrescriptionCancellations.SingleOrDefaultAsync(x => x.IdempotencyKey == key, ct);
    public Task<bool> CancellationExistsAsync(Guid prescriptionId, CancellationToken ct) => db.PrescriptionCancellations.AnyAsync(x => x.PrescriptionId == prescriptionId, ct);
    public Task<Invoice?> InvoiceForEncounterAsync(Guid encounterId, CancellationToken ct) => db.Invoices.SingleOrDefaultAsync(x => x.EncounterId == encounterId, ct);
    public Task<PrescriptionAmendment?> AmendmentByKeyAsync(string key, CancellationToken ct) => db.PrescriptionAmendments.SingleOrDefaultAsync(x => x.IdempotencyKey == key, ct);
    public async Task<BilledMedicinePrice?> BilledPriceAsync(Guid prescriptionItemId, CancellationToken ct)
    {
        var charge = await db.InvoiceMedicineItems.AsNoTracking().Where(x => x.PrescriptionItemId == prescriptionItemId).Select(x => new { x.Id, x.Quantity, x.UnitPrice }).SingleOrDefaultAsync(ct);
        if (charge is null) return null;
        var changes = await db.InvoiceAdjustments.AsNoTracking().Where(x => x.MedicineItemId == charge.Id).SumAsync(x => (decimal?)(x.Kind == InvoiceAdjustmentKind.Debit ? x.Amount : -x.Amount), ct) ?? 0m;
        return new BilledMedicinePrice(charge.Id, charge.UnitPrice, charge.Quantity * charge.UnitPrice + changes);
    }
    public async Task<IReadOnlyList<BilledMedicineCharge>> BilledChargesAsync(Guid prescriptionId, CancellationToken ct)
    {
        var rows = await (from charge in db.InvoiceMedicineItems.AsNoTracking()
                          join item in db.PrescriptionItems.AsNoTracking() on charge.PrescriptionItemId equals item.Id
                          where item.PrescriptionId == prescriptionId
                          select new { charge.Id, charge.Quantity, charge.UnitPrice }).ToListAsync(ct);
        var ids = rows.Select(x => x.Id).ToList();
        var adjustmentRows = await db.InvoiceAdjustments.AsNoTracking().Where(x => x.MedicineItemId != null && ids.Contains(x.MedicineItemId.Value))
            .GroupBy(x => x.MedicineItemId).Select(x => new { Id = x.Key, Net = x.Sum(a => a.Kind == InvoiceAdjustmentKind.Debit ? a.Amount : -a.Amount) }).ToListAsync(ct);
        var adjustments = adjustmentRows.Where(x => x.Id.HasValue).ToDictionary(x => x.Id.GetValueOrDefault(), x => x.Net);
        return rows.Select(x => new BilledMedicineCharge(x.Id, x.Quantity * x.UnitPrice + adjustments.GetValueOrDefault(x.Id))).ToList();
    }
    public async Task<T> InSerializableTransactionAsync<T>(Func<Task<T>> action, CancellationToken ct)
    {
        try
        {
            await using var transaction = await db.Database.BeginTransactionAsync(IsolationLevel.Serializable, ct);
            var result = await action();
            await transaction.CommitAsync(ct);
            return result;
        }
        catch (SqlException ex) when (ex.Number is 1205 or 3960 or 2601 or 2627)
        {
            throw new ConflictException("Concurrent inventory request conflict. Please retry.");
        }
    }
    public void Add<T>(T entity) where T : class => db.Add(entity);
    public Task SaveAsync(CancellationToken ct) => db.SaveChangesAsync(ct);
}
