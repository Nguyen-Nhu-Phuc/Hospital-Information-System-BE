using MediCore.Domain.Billing;

namespace MediCore.Contracts;

public sealed record InvoiceCreateRequest(Guid EncounterId, IReadOnlyList<InvoiceServiceInput> Services);
public sealed record InvoiceServiceInput(Guid ServiceId, int Quantity);
public sealed record PaymentRequest(decimal Amount, PaymentMethod Method, string IdempotencyKey);
public sealed record RefundRequest(decimal Amount, string Reason, string IdempotencyKey);
public sealed record InvoiceAdjustmentRequest(InvoiceAdjustmentKind Kind, decimal Amount, string Reason, string IdempotencyKey, Guid? ServiceItemId, Guid? MedicineItemId);
public sealed record PaymentReversalRequest(string Reason, string IdempotencyKey);
