namespace MediCore.Domain.Pharmacy;

public enum PrescriptionStatus { Draft, Signed, PartiallyDispensed, Dispensed, Cancelled }
public enum InventoryMovementKind { Receipt, Dispense, Adjustment, Reversal }

public sealed class Medicine
{
    public Guid Id { get; private set; } = Guid.NewGuid();
    public string Code { get; private set; } = "";
    public string Name { get; private set; } = "";
    public string Unit { get; private set; } = "";
    public string Category { get; private set; } = "";
    public int ReorderLevel { get; private set; }
    public bool IsActive { get; private set; } = true;
    private Medicine() { }
    public Medicine(string code, string name, string unit, string category, int reorderLevel)
    {
        if (string.IsNullOrWhiteSpace(code) || code.Length > 30 || string.IsNullOrWhiteSpace(name) || name.Length > 200 || string.IsNullOrWhiteSpace(unit) || unit.Length > 50 || string.IsNullOrWhiteSpace(category) || category.Length > 100 || reorderLevel < 0) throw new ArgumentException("Valid medicine code, name, unit, category and reorder level are required.");
        Code = code.Trim().ToUpperInvariant(); Name = name.Trim(); Unit = unit.Trim(); Category = category.Trim(); ReorderLevel = reorderLevel;
    }
}

public sealed class MedicinePrice
{
    public Guid Id { get; private set; } = Guid.NewGuid();
    public Guid MedicineId { get; private set; }
    public decimal Amount { get; private set; }
    public DateTimeOffset EffectiveFrom { get; private set; }
    public DateTimeOffset? EffectiveTo { get; private set; }
    private MedicinePrice() { }
    public MedicinePrice(Guid medicineId, decimal amount, DateTimeOffset effectiveFrom, DateTimeOffset? effectiveTo)
    {
        if (medicineId == Guid.Empty || amount <= 0 || decimal.Round(amount, 2) != amount || effectiveTo <= effectiveFrom)
            throw new ArgumentException("Valid medicine, positive two-decimal price and effective interval are required.");
        MedicineId = medicineId; Amount = amount; EffectiveFrom = effectiveFrom.ToUniversalTime(); EffectiveTo = effectiveTo?.ToUniversalTime();
    }
}

public sealed class MedicineBatch
{
    public Guid Id { get; private set; } = Guid.NewGuid();
    public Guid MedicineId { get; private set; }
    public string BatchNumber { get; private set; } = "";
    public DateOnly ExpiresOn { get; private set; }
    public int QuantityOnHand { get; private set; }
    public byte[] RowVersion { get; private set; } = [];
    private MedicineBatch() { }
    public MedicineBatch(Guid medicineId, string batchNumber, DateOnly expiresOn)
    {
        if (medicineId == Guid.Empty || string.IsNullOrWhiteSpace(batchNumber) || batchNumber.Length > 80 || expiresOn <= DateOnly.FromDateTime(DateTime.UtcNow)) throw new ArgumentException("Active medicine, batch number and future expiry are required.");
        MedicineId = medicineId; BatchNumber = batchNumber.Trim().ToUpperInvariant(); ExpiresOn = expiresOn;
    }
    public void ChangeStock(int delta)
    {
        if (delta == 0 || (long)QuantityOnHand + delta < 0 || (long)QuantityOnHand + delta > int.MaxValue) throw new InvalidOperationException("Inventory change would produce invalid stock.");
        QuantityOnHand += delta;
    }
}

public sealed class InventoryMovement
{
    public Guid Id { get; private set; } = Guid.NewGuid();
    public Guid BatchId { get; private set; }
    public InventoryMovementKind Kind { get; private set; }
    public int QuantityDelta { get; private set; }
    public Guid ActorId { get; private set; }
    public Guid? PrescriptionId { get; private set; }
    public string Reference { get; private set; } = "";
    public DateTimeOffset OccurredAt { get; private set; } = DateTimeOffset.UtcNow;
    private InventoryMovement() { }
    public InventoryMovement(Guid batchId, InventoryMovementKind kind, int quantityDelta, Guid actorId, string reference, Guid? prescriptionId = null)
    {
        if (batchId == Guid.Empty || actorId == Guid.Empty || quantityDelta == 0 || string.IsNullOrWhiteSpace(reference) || reference.Length > 100 || (kind is InventoryMovementKind.Receipt or InventoryMovementKind.Reversal && quantityDelta < 0) || (kind == InventoryMovementKind.Dispense && quantityDelta > 0)) throw new ArgumentException("Valid stock movement is required.");
        BatchId = batchId; Kind = kind; QuantityDelta = quantityDelta; ActorId = actorId; Reference = reference.Trim(); PrescriptionId = prescriptionId;
    }
}

public sealed class Prescription
{
    public Guid Id { get; private set; } = Guid.NewGuid();
    public Guid EncounterId { get; private set; }
    public Guid DoctorId { get; private set; }
    public PrescriptionStatus Status { get; private set; } = PrescriptionStatus.Draft;
    public DateTimeOffset CreatedAt { get; private set; } = DateTimeOffset.UtcNow;
    public DateTimeOffset? SignedAt { get; private set; }
    private Prescription() { }
    public Prescription(Guid encounterId, Guid doctorId)
    {
        if (encounterId == Guid.Empty || doctorId == Guid.Empty) throw new ArgumentException("Encounter and doctor are required.");
        EncounterId = encounterId; DoctorId = doctorId;
    }
    public void Sign(Guid actorId)
    {
        if (Status != PrescriptionStatus.Draft || actorId != DoctorId) throw new InvalidOperationException("Only the prescribing doctor can sign a draft.");
        Status = PrescriptionStatus.Signed; SignedAt = DateTimeOffset.UtcNow;
    }
    public void MarkDispensed(bool complete)
    {
        if (Status is not (PrescriptionStatus.Signed or PrescriptionStatus.PartiallyDispensed)) throw new InvalidOperationException("Prescription is not dispensable.");
        Status = complete ? PrescriptionStatus.Dispensed : PrescriptionStatus.PartiallyDispensed;
    }
    public void MarkAfterReversal(bool anyDispensed)
    {
        if (Status is not (PrescriptionStatus.Dispensed or PrescriptionStatus.PartiallyDispensed)) throw new InvalidOperationException("Prescription has no dispensations to reverse.");
        Status = anyDispensed ? PrescriptionStatus.PartiallyDispensed : PrescriptionStatus.Signed;
    }
    public void Cancel(Guid actorId)
    {
        if (actorId != DoctorId || Status is not (PrescriptionStatus.Draft or PrescriptionStatus.Signed)) throw new InvalidOperationException("Prescription cannot be cancelled.");
        Status = PrescriptionStatus.Cancelled;
    }
}

public sealed class PrescriptionCancellation
{
    public Guid Id { get; private set; } = Guid.NewGuid();
    public Guid PrescriptionId { get; private set; }
    public Guid ActorId { get; private set; }
    public string Reason { get; private set; } = "";
    public string IdempotencyKey { get; private set; } = "";
    public DateTimeOffset CancelledAt { get; private set; } = DateTimeOffset.UtcNow;
    private PrescriptionCancellation() { }
    public PrescriptionCancellation(Guid prescriptionId, Guid actorId, string reason, string idempotencyKey)
    {
        if (prescriptionId == Guid.Empty || actorId == Guid.Empty || string.IsNullOrWhiteSpace(reason) || reason.Length > 500 || string.IsNullOrWhiteSpace(idempotencyKey) || idempotencyKey.Length > 100)
            throw new ArgumentException("Prescription, actor, cancellation reason and key are required.");
        PrescriptionId = prescriptionId; ActorId = actorId; Reason = reason.Trim(); IdempotencyKey = idempotencyKey.Trim();
    }
}

public sealed class PrescriptionAmendment
{
    public Guid Id { get; private set; } = Guid.NewGuid();
    public Guid PrescriptionItemId { get; private set; }
    public int PreviousQuantity { get; private set; }
    public int NewQuantity { get; private set; }
    public Guid ActorId { get; private set; }
    public string Reason { get; private set; } = "";
    public string IdempotencyKey { get; private set; } = "";
    public DateTimeOffset AmendedAt { get; private set; } = DateTimeOffset.UtcNow;
    private PrescriptionAmendment() { }
    public PrescriptionAmendment(Guid itemId, int previousQuantity, int newQuantity, Guid actorId, string reason, string idempotencyKey)
    {
        if (itemId == Guid.Empty || actorId == Guid.Empty || previousQuantity is < 1 or > 100000 || newQuantity is < 1 or > 100000 || previousQuantity == newQuantity || string.IsNullOrWhiteSpace(reason) || reason.Length > 500 || string.IsNullOrWhiteSpace(idempotencyKey) || idempotencyKey.Length > 100)
            throw new ArgumentException("Valid amendment quantities, actor, reason and key are required.");
        PrescriptionItemId = itemId; PreviousQuantity = previousQuantity; NewQuantity = newQuantity; ActorId = actorId; Reason = reason.Trim(); IdempotencyKey = idempotencyKey.Trim();
    }
}

public sealed class PrescriptionItem
{
    public Guid Id { get; private set; } = Guid.NewGuid();
    public Guid PrescriptionId { get; private set; }
    public Guid MedicineId { get; private set; }
    public string Dose { get; private set; } = "";
    public string Route { get; private set; } = "";
    public string Frequency { get; private set; } = "";
    public int DurationDays { get; private set; }
    public int Quantity { get; private set; }
    public int DispensedQuantity { get; private set; }
    private PrescriptionItem() { }
    public PrescriptionItem(Guid prescriptionId, Guid medicineId, string dose, string route, string frequency, int durationDays, int quantity)
    {
        if (prescriptionId == Guid.Empty || medicineId == Guid.Empty || string.IsNullOrWhiteSpace(dose) || dose.Length > 100 || string.IsNullOrWhiteSpace(route) || route.Length > 100 || string.IsNullOrWhiteSpace(frequency) || frequency.Length > 100 || durationDays < 1 || durationDays > 365 || quantity < 1 || quantity > 100000) throw new ArgumentException("Valid prescription item is required.");
        PrescriptionId = prescriptionId; MedicineId = medicineId; Dose = dose.Trim(); Route = route.Trim(); Frequency = frequency.Trim(); DurationDays = durationDays; Quantity = quantity;
    }
    public void Dispense(int quantity)
    {
        if (quantity < 1 || quantity > Quantity - DispensedQuantity) throw new InvalidOperationException("Dispensed quantity exceeds remaining prescription quantity.");
        DispensedQuantity += quantity;
    }
    public void ReverseDispense(int quantity)
    {
        if (quantity < 1 || quantity > DispensedQuantity) throw new InvalidOperationException("Reversal exceeds dispensed quantity.");
        DispensedQuantity -= quantity;
    }
    public void AmendQuantity(int newQuantity)
    {
        if (newQuantity is < 1 or > 100000 || newQuantity == Quantity || newQuantity < DispensedQuantity)
            throw new InvalidOperationException("Amended quantity must differ and cannot be below dispensed quantity.");
        Quantity = newQuantity;
    }
}

public sealed class DispensingRecord
{
    public Guid Id { get; private set; } = Guid.NewGuid();
    public Guid PrescriptionId { get; private set; }
    public Guid PrescriptionItemId { get; private set; }
    public Guid BatchId { get; private set; }
    public int Quantity { get; private set; }
    public Guid ActorId { get; private set; }
    public string IdempotencyKey { get; private set; } = "";
    public DateTimeOffset DispensedAt { get; private set; } = DateTimeOffset.UtcNow;
    private DispensingRecord() { }
    public DispensingRecord(Guid prescriptionId, Guid itemId, Guid batchId, int quantity, Guid actorId, string idempotencyKey)
    {
        if (prescriptionId == Guid.Empty || itemId == Guid.Empty || batchId == Guid.Empty || actorId == Guid.Empty || quantity < 1 || string.IsNullOrWhiteSpace(idempotencyKey) || idempotencyKey.Length > 100) throw new ArgumentException("Valid dispense request is required.");
        PrescriptionId = prescriptionId; PrescriptionItemId = itemId; BatchId = batchId; Quantity = quantity; ActorId = actorId; IdempotencyKey = idempotencyKey.Trim();
    }
}

public sealed class DispenseCommand
{
    public Guid Id { get; private set; } = Guid.NewGuid();
    public string Key { get; private set; } = "";
    public Guid PrescriptionItemId { get; private set; }
    public int Quantity { get; private set; }
    public DateTimeOffset CompletedAt { get; private set; } = DateTimeOffset.UtcNow;
    private DispenseCommand() { }
    public DispenseCommand(string key, Guid itemId, int quantity)
    {
        if (string.IsNullOrWhiteSpace(key) || key.Length > 100 || itemId == Guid.Empty || quantity < 1) throw new ArgumentException("Valid dispense command key, item and quantity are required.");
        Key = key.Trim(); PrescriptionItemId = itemId; Quantity = quantity;
    }
}

public sealed class DispensingReversal
{
    public Guid Id { get; private set; } = Guid.NewGuid();
    public Guid DispensingRecordId { get; private set; }
    public Guid ActorId { get; private set; }
    public string Reason { get; private set; } = "";
    public DateTimeOffset ReversedAt { get; private set; } = DateTimeOffset.UtcNow;
    private DispensingReversal() { }
    public DispensingReversal(Guid recordId, Guid actorId, string reason)
    {
        if (recordId == Guid.Empty || actorId == Guid.Empty || string.IsNullOrWhiteSpace(reason) || reason.Length > 500) throw new ArgumentException("Dispense record, actor and reversal reason are required.");
        DispensingRecordId = recordId; ActorId = actorId; Reason = reason.Trim();
    }
}
