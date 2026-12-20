namespace MediCore.Domain.Billing;

public enum InvoiceStatus { Unpaid, PartiallyPaid, Paid, Voided }
public enum PaymentMethod { Cash, BankTransfer, Simulated }
public enum InvoiceAdjustmentKind { Debit, Credit }

public sealed class Invoice
{
    public Guid Id { get; private set; } = Guid.NewGuid();
    public Guid EncounterId { get; private set; }
    public decimal Total { get; private set; }
    public decimal Paid { get; private set; }
    public decimal Refunded { get; private set; }
    public InvoiceStatus Status { get; private set; } = InvoiceStatus.Unpaid;
    public DateTimeOffset CreatedAt { get; private set; } = DateTimeOffset.UtcNow;
    public byte[] RowVersion { get; private set; } = [];
    private Invoice() { }
    public Invoice(Guid encounterId)
    {
        if (encounterId == Guid.Empty) throw new ArgumentException("Encounter is required.");
        EncounterId = encounterId;
    }
    public void AddCharge(decimal amount)
    {
        if (Status == InvoiceStatus.Voided || Paid > 0 || amount <= 0 || decimal.Round(amount, 2) != amount) throw new InvalidOperationException("Charges can only be added to unpaid invoices with valid amounts.");
        Total = checked(Total + amount);
    }
    public void ApplyAdjustment(InvoiceAdjustmentKind kind, decimal amount)
    {
        if (Status == InvoiceStatus.Voided || !Enum.IsDefined(kind) || amount <= 0 || decimal.Round(amount, 2) != amount)
            throw new InvalidOperationException("Valid adjustment on a non-void invoice is required.");
        var next = kind == InvoiceAdjustmentKind.Debit ? checked(Total + amount) : Total - amount;
        if (next < Paid - Refunded || next < 0) throw new InvalidOperationException("Credit would reduce the invoice below net collected amount.");
        Total = next;
        RefreshStatus();
    }
    public void RecordPayment(decimal amount)
    {
        if (Status == InvoiceStatus.Voided || amount <= 0 || decimal.Round(amount, 2) != amount || amount > Total - (Paid - Refunded)) throw new InvalidOperationException("Payment exceeds outstanding balance or invoice is voided.");
        Paid = checked(Paid + amount); RefreshStatus();
    }
    public void RecordRefund(decimal amount)
    {
        if (Status == InvoiceStatus.Voided || amount <= 0 || decimal.Round(amount, 2) != amount || amount > Paid - Refunded) throw new InvalidOperationException("Refund exceeds net collected amount.");
        Refunded = checked(Refunded + amount); RefreshStatus();
    }
    public void Void()
    {
        if (Paid != Refunded) throw new InvalidOperationException("A paid invoice must be fully refunded before voiding.");
        Status = InvoiceStatus.Voided;
    }
    private void RefreshStatus() => Status = Paid - Refunded == 0 ? InvoiceStatus.Unpaid : Paid - Refunded == Total ? InvoiceStatus.Paid : InvoiceStatus.PartiallyPaid;
}

public sealed class InvoiceItem
{
    public Guid Id { get; private set; } = Guid.NewGuid();
    public Guid InvoiceId { get; private set; }
    public Guid ServiceId { get; private set; }
    public string Description { get; private set; } = "";
    public int Quantity { get; private set; }
    public decimal UnitPrice { get; private set; }
    public decimal Total => Quantity * UnitPrice;
    private InvoiceItem() { }
    public InvoiceItem(Guid invoiceId, Guid serviceId, string description, int quantity, decimal unitPrice)
    {
        if (invoiceId == Guid.Empty || serviceId == Guid.Empty || string.IsNullOrWhiteSpace(description) || description.Length > 200 || quantity < 1 || quantity > 100000 || unitPrice < 0 || decimal.Round(unitPrice, 2) != unitPrice) throw new ArgumentException("Valid invoice item is required.");
        InvoiceId = invoiceId; ServiceId = serviceId; Description = description.Trim(); Quantity = quantity; UnitPrice = unitPrice;
    }
}

public sealed class InvoiceMedicineItem
{
    public Guid Id { get; private set; } = Guid.NewGuid();
    public Guid InvoiceId { get; private set; }
    public Guid PrescriptionItemId { get; private set; }
    public Guid MedicineId { get; private set; }
    public string Description { get; private set; } = "";
    public int Quantity { get; private set; }
    public decimal UnitPrice { get; private set; }
    public decimal Total => checked(Quantity * UnitPrice);
    private InvoiceMedicineItem() { }
    public InvoiceMedicineItem(Guid invoiceId, Guid prescriptionItemId, Guid medicineId, string description, int quantity, decimal unitPrice)
    {
        if (invoiceId == Guid.Empty || prescriptionItemId == Guid.Empty || medicineId == Guid.Empty || string.IsNullOrWhiteSpace(description) || description.Length > 200 || quantity is < 1 or > 100000 || unitPrice <= 0 || decimal.Round(unitPrice, 2) != unitPrice)
            throw new ArgumentException("Valid prescription medicine charge is required.");
        InvoiceId = invoiceId; PrescriptionItemId = prescriptionItemId; MedicineId = medicineId; Description = description.Trim(); Quantity = quantity; UnitPrice = unitPrice;
    }
}

public sealed class InvoiceAdjustment
{
    public Guid Id { get; private set; } = Guid.NewGuid();
    public Guid InvoiceId { get; private set; }
    public Guid? ServiceItemId { get; private set; }
    public Guid? MedicineItemId { get; private set; }
    public InvoiceAdjustmentKind Kind { get; private set; }
    public decimal Amount { get; private set; }
    public Guid ActorId { get; private set; }
    public string Reason { get; private set; } = "";
    public string IdempotencyKey { get; private set; } = "";
    public DateTimeOffset CreatedAt { get; private set; } = DateTimeOffset.UtcNow;
    private InvoiceAdjustment() { }
    public InvoiceAdjustment(Guid invoiceId, Guid? serviceItemId, Guid? medicineItemId, InvoiceAdjustmentKind kind, decimal amount, Guid actorId, string reason, string idempotencyKey)
    {
        if (invoiceId == Guid.Empty || actorId == Guid.Empty || serviceItemId == Guid.Empty || medicineItemId == Guid.Empty || (serviceItemId != null && medicineItemId != null) || !Enum.IsDefined(kind) || amount <= 0 || decimal.Round(amount, 2) != amount || string.IsNullOrWhiteSpace(reason) || reason.Length > 500 || string.IsNullOrWhiteSpace(idempotencyKey) || idempotencyKey.Length > 100)
            throw new ArgumentException("Valid adjustment amount, source, reason and key are required.");
        InvoiceId = invoiceId; ServiceItemId = serviceItemId; MedicineItemId = medicineItemId; Kind = kind; Amount = amount; ActorId = actorId; Reason = reason.Trim(); IdempotencyKey = idempotencyKey.Trim();
    }
}

public sealed class Payment
{
    public Guid Id { get; private set; } = Guid.NewGuid();
    public Guid InvoiceId { get; private set; }
    public decimal Amount { get; private set; }
    public PaymentMethod Method { get; private set; }
    public Guid ActorId { get; private set; }
    public string IdempotencyKey { get; private set; } = "";
    public DateTimeOffset PaidAt { get; private set; } = DateTimeOffset.UtcNow;
    private Payment() { }
    public Payment(Guid invoiceId, decimal amount, PaymentMethod method, Guid actorId, string idempotencyKey)
    {
        if (invoiceId == Guid.Empty || actorId == Guid.Empty || amount <= 0 || decimal.Round(amount, 2) != amount || string.IsNullOrWhiteSpace(idempotencyKey) || idempotencyKey.Length > 100 || !Enum.IsDefined(method)) throw new ArgumentException("Valid payment is required.");
        InvoiceId = invoiceId; Amount = amount; Method = method; ActorId = actorId; IdempotencyKey = idempotencyKey.Trim();
    }
}

public sealed class Refund
{
    public Guid Id { get; private set; } = Guid.NewGuid();
    public Guid InvoiceId { get; private set; }
    public Guid? PaymentId { get; private set; }
    public decimal Amount { get; private set; }
    public Guid ActorId { get; private set; }
    public string Reason { get; private set; } = "";
    public string IdempotencyKey { get; private set; } = "";
    public DateTimeOffset RefundedAt { get; private set; } = DateTimeOffset.UtcNow;
    private Refund() { }
    public Refund(Guid invoiceId, decimal amount, Guid actorId, string reason, string idempotencyKey, Guid? paymentId = null)
    {
        if (invoiceId == Guid.Empty || actorId == Guid.Empty || paymentId == Guid.Empty || amount <= 0 || decimal.Round(amount, 2) != amount || string.IsNullOrWhiteSpace(reason) || reason.Length > 500 || string.IsNullOrWhiteSpace(idempotencyKey) || idempotencyKey.Length > 100) throw new ArgumentException("Valid refund is required.");
        InvoiceId = invoiceId; PaymentId = paymentId; Amount = amount; ActorId = actorId; Reason = reason.Trim(); IdempotencyKey = idempotencyKey.Trim();
    }
}
