using MediCore.Contracts;
using MediCore.Domain.Pharmacy;
using MediCore.Domain.Visits;
using MediCore.Domain.Billing;

namespace MediCore.Application.Pharmacy;

public sealed record BilledMedicineCharge(Guid MedicineItemId, decimal NetAmount);
public sealed record BilledMedicinePrice(Guid MedicineItemId, decimal UnitPrice, decimal NetAmount);

public interface IPharmacyStore
{
    Task<Encounter?> EncounterAsync(Guid id, CancellationToken ct);
    Task<bool> DoctorAssignedAsync(Guid encounterId, Guid actorId, CancellationToken ct);
    Task<Medicine?> MedicineAsync(Guid id, CancellationToken ct);
    Task<MedicineBatch?> BatchAsync(Guid id, CancellationToken ct);
    Task<Prescription?> PrescriptionAsync(Guid id, CancellationToken ct);
    Task<PrescriptionItem?> ItemAsync(Guid id, CancellationToken ct);
    Task<IReadOnlyList<PrescriptionItem>> ItemsAsync(Guid prescriptionId, CancellationToken ct);
    Task<IReadOnlyList<MedicineBatch>> AvailableBatchesAsync(Guid medicineId, CancellationToken ct);
    Task<DispenseCommand?> DispenseCommandAsync(string key, CancellationToken ct);
    Task<DispensingRecord?> DispensingRecordAsync(Guid id, CancellationToken ct);
    Task<bool> ReversalExistsAsync(Guid dispensingRecordId, CancellationToken ct);
    Task<bool> MedicinePriceOverlapsAsync(Guid medicineId, DateTimeOffset from, DateTimeOffset? to, CancellationToken ct);
    Task<bool> InvoiceExistsForEncounterAsync(Guid encounterId, CancellationToken ct);
    Task<int?> BilledQuantityAsync(Guid prescriptionItemId, CancellationToken ct);
    Task<PrescriptionCancellation?> CancellationByKeyAsync(string key, CancellationToken ct);
    Task<bool> CancellationExistsAsync(Guid prescriptionId, CancellationToken ct);
    Task<Invoice?> InvoiceForEncounterAsync(Guid encounterId, CancellationToken ct);
    Task<IReadOnlyList<BilledMedicineCharge>> BilledChargesAsync(Guid prescriptionId, CancellationToken ct);
    Task<BilledMedicinePrice?> BilledPriceAsync(Guid prescriptionItemId, CancellationToken ct);
    Task<PrescriptionAmendment?> AmendmentByKeyAsync(string key, CancellationToken ct);
    Task<T> InSerializableTransactionAsync<T>(Func<Task<T>> action, CancellationToken ct);
    void Add<T>(T entity) where T : class;
    Task SaveAsync(CancellationToken ct);
}

public sealed class PharmacyService(IPharmacyStore store)
{
    public async Task<Guid> CreateMedicineAsync(MedicineCreateRequest request, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(request);
        var medicine = new Medicine(request.Code, request.Name, request.Unit, request.Category, request.ReorderLevel);
        store.Add(medicine); await store.SaveAsync(ct); return medicine.Id;
    }

    public Task<Guid> AddMedicinePriceAsync(Guid medicineId, MedicinePriceRequest request, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(request);
        return store.InSerializableTransactionAsync(async () =>
        {
            if (await store.MedicineAsync(medicineId, ct) is not { IsActive: true }) throw new NotFoundException("Active medicine not found.");
            var price = new MedicinePrice(medicineId, request.Amount, request.EffectiveFrom, request.EffectiveTo);
            if (await store.MedicinePriceOverlapsAsync(medicineId, price.EffectiveFrom, price.EffectiveTo, ct)) throw new ConflictException("Medicine price interval overlaps an existing price.");
            store.Add(price); await store.SaveAsync(ct); return price.Id;
        }, ct);
    }

    public async Task<Guid> CreateBatchAsync(BatchCreateRequest request, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (await store.MedicineAsync(request.MedicineId, ct) is not { IsActive: true }) throw new NotFoundException("Active medicine not found.");
        var batch = new MedicineBatch(request.MedicineId, request.BatchNumber, request.ExpiresOn);
        store.Add(batch); await store.SaveAsync(ct); return batch.Id;
    }

    public Task<int> ChangeStockAsync(Guid batchId, int quantityDelta, string reference, Guid actorId, CancellationToken ct) =>
        store.InSerializableTransactionAsync(async () =>
        {
            var batch = await store.BatchAsync(batchId, ct) ?? throw new NotFoundException("Batch not found.");
            if (batch.ExpiresOn <= DateOnly.FromDateTime(DateTime.UtcNow)) throw new ConflictException("Expired batch cannot receive stock changes through this operation.");
            batch.ChangeStock(quantityDelta);
            store.Add(new InventoryMovement(batchId, quantityDelta > 0 ? InventoryMovementKind.Receipt : InventoryMovementKind.Adjustment, quantityDelta, actorId, reference));
            await store.SaveAsync(ct);
            return batch.QuantityOnHand;
        }, ct);

    public async Task<Guid> CreatePrescriptionAsync(PrescriptionCreateRequest request, Guid actorId, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (request.Items is null || request.Items.Count is < 1 or > 100) throw new ArgumentException("One to 100 prescription items are required.");
        var encounter = await store.EncounterAsync(request.EncounterId, ct) ?? throw new NotFoundException("Encounter not found.");
        if (encounter.Status != EncounterStatus.InProgress || !await store.DoctorAssignedAsync(encounter.Id, actorId, ct)) throw new ForbiddenException("An assigned doctor with an active examination is required.");
        var prescription = new Prescription(request.EncounterId, actorId);
        foreach (var input in request.Items)
        {
            if (await store.MedicineAsync(input.MedicineId, ct) is not { IsActive: true }) throw new NotFoundException("Active medicine not found.");
            store.Add(new PrescriptionItem(prescription.Id, input.MedicineId, input.Dose, input.Route, input.Frequency, input.DurationDays, input.Quantity));
        }
        store.Add(prescription); await store.SaveAsync(ct); return prescription.Id;
    }

    public async Task SignAsync(Guid id, Guid actorId, CancellationToken ct) => await store.InSerializableTransactionAsync(async () =>
    {
        var prescription = await store.PrescriptionAsync(id, ct) ?? throw new NotFoundException("Prescription not found.");
        if (!await store.DoctorAssignedAsync(prescription.EncounterId, actorId, ct)) throw new ForbiddenException("Assigned doctor required.");
        if (await store.InvoiceExistsForEncounterAsync(prescription.EncounterId, ct)) throw new ConflictException("Sign prescriptions before invoice creation to prevent unbilled medicines.");
        prescription.Sign(actorId); await store.SaveAsync(ct); return true;
    }, ct);

    public Task<Guid> CancelAsync(Guid id, PrescriptionCancelRequest request, Guid actorId, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(request);
        return store.InSerializableTransactionAsync(async () =>
        {
            var prior = await store.CancellationByKeyAsync(request.IdempotencyKey, ct);
            if (prior is not null)
            {
                if (prior.PrescriptionId != id || prior.Reason != request.Reason?.Trim()) throw new ConflictException("Idempotency key was used for another cancellation.");
                return prior.Id;
            }
            if (await store.CancellationExistsAsync(id, ct)) throw new ConflictException("Prescription has already been cancelled.");
            var prescription = await store.PrescriptionAsync(id, ct) ?? throw new NotFoundException("Prescription not found.");
            if (!await store.DoctorAssignedAsync(prescription.EncounterId, actorId, ct)) throw new ForbiddenException("Assigned doctor required.");
            var cancellation = new PrescriptionCancellation(id, actorId, request.Reason, request.IdempotencyKey);
            prescription.Cancel(actorId);
            var invoice = await store.InvoiceForEncounterAsync(prescription.EncounterId, ct);
            if (invoice is not null)
            {
                foreach (var charge in await store.BilledChargesAsync(id, ct))
                {
                    if (charge.NetAmount <= 0) continue;
                    invoice.ApplyAdjustment(InvoiceAdjustmentKind.Credit, charge.NetAmount);
                    store.Add(new InvoiceAdjustment(invoice.Id, null, charge.MedicineItemId, InvoiceAdjustmentKind.Credit, charge.NetAmount, actorId, cancellation.Reason, $"Cancel:{cancellation.Id}:{charge.MedicineItemId}"));
                }
            }
            store.Add(cancellation); await store.SaveAsync(ct); return cancellation.Id;
        }, ct);
    }

    public Task<Guid> AmendQuantityAsync(Guid prescriptionId, Guid itemId, PrescriptionAmendRequest request, Guid actorId, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(request);
        return store.InSerializableTransactionAsync(async () =>
        {
            var prior = await store.AmendmentByKeyAsync(request.IdempotencyKey, ct);
            if (prior is not null)
            {
                if (prior.PrescriptionItemId != itemId || prior.NewQuantity != request.Quantity || prior.Reason != request.Reason?.Trim()) throw new ConflictException("Idempotency key was used for another amendment.");
                return prior.Id;
            }
            var prescription = await store.PrescriptionAsync(prescriptionId, ct) ?? throw new NotFoundException("Prescription not found.");
            if (!await store.DoctorAssignedAsync(prescription.EncounterId, actorId, ct) || prescription.DoctorId != actorId) throw new ForbiddenException("Prescribing doctor required.");
            if (prescription.Status is not (PrescriptionStatus.Signed or PrescriptionStatus.PartiallyDispensed)) throw new ConflictException("Prescription cannot be amended in its current state.");
            var item = await store.ItemAsync(itemId, ct) ?? throw new NotFoundException("Prescription item not found.");
            if (item.PrescriptionId != prescriptionId) throw new NotFoundException("Prescription item not found.");
            var amendment = new PrescriptionAmendment(itemId, item.Quantity, request.Quantity, actorId, request.Reason, request.IdempotencyKey);
            if (request.Quantity < item.DispensedQuantity) throw new ConflictException("Amended quantity cannot be below dispensed quantity.");
            var invoice = await store.InvoiceForEncounterAsync(prescription.EncounterId, ct);
            if (invoice is not null)
            {
                var billed = await store.BilledPriceAsync(itemId, ct) ?? throw new ConflictException("Prescription item has no medicine charge on the invoice.");
                var delta = request.Quantity - item.Quantity;
                var amount = checked(Math.Abs((decimal)delta) * billed.UnitPrice);
                if (delta < 0 && amount > billed.NetAmount) throw new ConflictException("Amendment credit exceeds medicine charge balance.");
                var kind = delta > 0 ? InvoiceAdjustmentKind.Debit : InvoiceAdjustmentKind.Credit;
                invoice.ApplyAdjustment(kind, amount);
                store.Add(new InvoiceAdjustment(invoice.Id, null, billed.MedicineItemId, kind, amount, actorId, amendment.Reason, $"Amend:{amendment.Id}"));
            }
            item.AmendQuantity(request.Quantity);
            if (prescription.Status == PrescriptionStatus.PartiallyDispensed && (await store.ItemsAsync(prescriptionId, ct)).All(x => x.DispensedQuantity == x.Quantity)) prescription.MarkDispensed(true);
            store.Add(amendment); await store.SaveAsync(ct); return amendment.Id;
        }, ct);
    }

    public Task<int> DispenseAsync(Guid prescriptionId, DispenseRequest request, Guid actorId, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(request);
        return store.InSerializableTransactionAsync(async () =>
        {
            var prior = await store.DispenseCommandAsync(request.IdempotencyKey, ct);
            if (prior is not null)
            {
                if (prior.PrescriptionItemId != request.ItemId || prior.Quantity != request.Quantity) throw new ConflictException("Idempotency key was used for a different dispense request.");
                return prior.Quantity;
            }
            var prescription = await store.PrescriptionAsync(prescriptionId, ct) ?? throw new NotFoundException("Prescription not found.");
            if (prescription.Status is not (PrescriptionStatus.Signed or PrescriptionStatus.PartiallyDispensed)) throw new ConflictException("Prescription is not signed and dispensable.");
            var item = await store.ItemAsync(request.ItemId, ct) ?? throw new NotFoundException("Prescription item not found.");
            if (item.PrescriptionId != prescriptionId || request.Quantity < 1 || request.Quantity > item.Quantity - item.DispensedQuantity) throw new ConflictException("Dispense quantity exceeds the prescribed remainder.");
            var billed = await store.BilledQuantityAsync(item.Id, ct);
            if (await store.InvoiceExistsForEncounterAsync(prescription.EncounterId, ct) && (billed is null || item.DispensedQuantity + request.Quantity > billed)) throw new ConflictException("Dispense quantity exceeds billed prescription quantity.");
            var remaining = request.Quantity;
            foreach (var batch in await store.AvailableBatchesAsync(item.MedicineId, ct))
            {
                if (remaining == 0) break;
                var take = Math.Min(batch.QuantityOnHand, remaining);
                if (take == 0) continue;
                batch.ChangeStock(-take);
                store.Add(new InventoryMovement(batch.Id, InventoryMovementKind.Dispense, -take, actorId, request.IdempotencyKey, prescriptionId));
                store.Add(new DispensingRecord(prescriptionId, item.Id, batch.Id, take, actorId, request.IdempotencyKey));
                remaining -= take;
            }
            if (remaining != 0) throw new ConflictException("Insufficient unexpired stock.");
            item.Dispense(request.Quantity);
            var items = await store.ItemsAsync(prescriptionId, ct);
            prescription.MarkDispensed(items.All(x => x.DispensedQuantity == x.Quantity));
            store.Add(new DispenseCommand(request.IdempotencyKey, item.Id, request.Quantity));
            await store.SaveAsync(ct);
            return request.Quantity;
        }, ct);
    }

    public Task<Guid> ReverseAsync(Guid dispensingRecordId, string reason, Guid actorId, CancellationToken ct) =>
        store.InSerializableTransactionAsync(async () =>
        {
            var record = await store.DispensingRecordAsync(dispensingRecordId, ct) ?? throw new NotFoundException("Dispensing record not found.");
            if (await store.ReversalExistsAsync(dispensingRecordId, ct)) throw new ConflictException("Dispensation has already been reversed.");
            var prescription = await store.PrescriptionAsync(record.PrescriptionId, ct) ?? throw new NotFoundException("Prescription not found.");
            var item = await store.ItemAsync(record.PrescriptionItemId, ct) ?? throw new NotFoundException("Prescription item not found.");
            var batch = await store.BatchAsync(record.BatchId, ct) ?? throw new NotFoundException("Medicine batch not found.");
            var reversal = new DispensingReversal(record.Id, actorId, reason);
            batch.ChangeStock(record.Quantity);
            item.ReverseDispense(record.Quantity);
            prescription.MarkAfterReversal((await store.ItemsAsync(prescription.Id, ct)).Any(x => x.DispensedQuantity > 0));
            store.Add(new InventoryMovement(batch.Id, InventoryMovementKind.Reversal, record.Quantity, actorId, record.Id.ToString(), prescription.Id));
            store.Add(reversal);
            await store.SaveAsync(ct);
            return reversal.Id;
        }, ct);
}
