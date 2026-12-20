using MediCore.Contracts;
using MediCore.Domain.Billing;

namespace MediCore.Application.Billing;

public sealed record PricedService(Guid Id, string Name, decimal Price);
public sealed record PrescribedMedicine(Guid PrescriptionItemId, Guid MedicineId, string Name, int Quantity, decimal? UnitPrice);

public interface IBillingStore
{
    Task<bool> EncounterExistsAsync(Guid id, CancellationToken ct);
    Task<bool> InvoiceExistsForEncounterAsync(Guid encounterId, CancellationToken ct);
    Task<PricedService?> CurrentPriceAsync(Guid serviceId, DateTimeOffset now, CancellationToken ct);
    Task<IReadOnlyList<Guid>> OrderedServiceIdsAsync(Guid encounterId, CancellationToken ct);
    Task<IReadOnlyList<PrescribedMedicine>> PrescribedMedicinesAsync(Guid encounterId, DateTimeOffset now, CancellationToken ct);
    Task<Invoice?> InvoiceAsync(Guid id, CancellationToken ct);
    Task<Payment?> PaymentByKeyAsync(string key, CancellationToken ct);
    Task<Payment?> PaymentAsync(Guid id, CancellationToken ct);
    Task<bool> PaymentReversedAsync(Guid paymentId, CancellationToken ct);
    Task<Refund?> RefundByKeyAsync(string key, CancellationToken ct);
    Task<InvoiceAdjustment?> AdjustmentByKeyAsync(string key, CancellationToken ct);
    Task<decimal?> ServiceItemNetChargeAsync(Guid invoiceId, Guid itemId, CancellationToken ct);
    Task<decimal?> MedicineItemNetChargeAsync(Guid invoiceId, Guid itemId, CancellationToken ct);
    Task<T> InSerializableTransactionAsync<T>(Func<Task<T>> action, CancellationToken ct);
    void Add<T>(T entity) where T : class;
    Task SaveAsync(CancellationToken ct);
}

public sealed class BillingService(IBillingStore store)
{
    public Task<Guid> CreateInvoiceAsync(InvoiceCreateRequest request, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (request.Services is null || request.Services.Count > 100) throw new ArgumentException("At most 100 billed services are allowed.");
        if (request.Services.GroupBy(x => x.ServiceId).Any(x => x.Count() > 1)) throw new ArgumentException("Duplicate services are not allowed in one invoice.");
        return store.InSerializableTransactionAsync(async () =>
        {
            if (!await store.EncounterExistsAsync(request.EncounterId, ct)) throw new NotFoundException("Encounter not found.");
            if (await store.InvoiceExistsForEncounterAsync(request.EncounterId, ct)) throw new ConflictException("Encounter already has an invoice.");
            var ordered = await store.OrderedServiceIdsAsync(request.EncounterId, ct);
            var medicines = await store.PrescribedMedicinesAsync(request.EncounterId, DateTimeOffset.UtcNow, ct);
            if (ordered.Any(id => request.Services.Any(x => x.ServiceId == id))) throw new ConflictException("Ordered laboratory or imaging service must not be billed manually again.");
            var lines = request.Services.Concat(ordered.Select(id => new InvoiceServiceInput(id, 1))).GroupBy(x => x.ServiceId).Select(g => new InvoiceServiceInput(g.Key, checked(g.Sum(x => x.Quantity)))).ToList();
            if (lines.Count + medicines.Count is < 1 or > 100) throw new ArgumentException("One to 100 distinct billed items are required.");
            var invoice = new Invoice(request.EncounterId);
            var now = DateTimeOffset.UtcNow;
            foreach (var service in lines)
            {
                if (service.Quantity is < 1 or > 100000) throw new ArgumentException("Valid service quantity is required.");
                var price = await store.CurrentPriceAsync(service.ServiceId, now, ct) ?? throw new NotFoundException("Active service price not found.");
                var line = new InvoiceItem(invoice.Id, price.Id, price.Name, service.Quantity, price.Price);
                invoice.AddCharge(line.Total);
                store.Add(line);
            }
            foreach (var medicine in medicines)
            {
                if (medicine.UnitPrice is not decimal unitPrice) throw new ConflictException("An active price is required for every signed prescription medicine.");
                var line = new InvoiceMedicineItem(invoice.Id, medicine.PrescriptionItemId, medicine.MedicineId, medicine.Name, medicine.Quantity, unitPrice);
                invoice.AddCharge(line.Total);
                store.Add(line);
            }
            store.Add(invoice); await store.SaveAsync(ct);
            return invoice.Id;
        }, ct);
    }

    public Task<Guid> PayAsync(Guid invoiceId, PaymentRequest request, Guid actorId, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(request);
        return store.InSerializableTransactionAsync(async () =>
        {
            var prior = await store.PaymentByKeyAsync(request.IdempotencyKey, ct);
            if (prior is not null)
            {
                if (prior.InvoiceId != invoiceId || prior.Amount != request.Amount || prior.Method != request.Method) throw new ConflictException("Idempotency key was used for another payment.");
                return prior.Id;
            }
            var invoice = await store.InvoiceAsync(invoiceId, ct) ?? throw new NotFoundException("Invoice not found.");
            invoice.RecordPayment(request.Amount);
            var payment = new Payment(invoiceId, request.Amount, request.Method, actorId, request.IdempotencyKey);
            store.Add(payment); await store.SaveAsync(ct);
            return payment.Id;
        }, ct);
    }

    public Task<Guid> RefundAsync(Guid invoiceId, RefundRequest request, Guid actorId, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(request);
        return store.InSerializableTransactionAsync(async () =>
        {
            var prior = await store.RefundByKeyAsync(request.IdempotencyKey, ct);
            if (prior is not null)
            {
                if (prior.InvoiceId != invoiceId || prior.Amount != request.Amount || prior.Reason != request.Reason?.Trim()) throw new ConflictException("Idempotency key was used for another refund.");
                return prior.Id;
            }
            var invoice = await store.InvoiceAsync(invoiceId, ct) ?? throw new NotFoundException("Invoice not found.");
            invoice.RecordRefund(request.Amount);
            var refund = new Refund(invoiceId, request.Amount, actorId, request.Reason, request.IdempotencyKey);
            store.Add(refund); await store.SaveAsync(ct);
            return refund.Id;
        }, ct);
    }

    public Task<Guid> ReversePaymentAsync(Guid paymentId, PaymentReversalRequest request, Guid actorId, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(request);
        return store.InSerializableTransactionAsync(async () =>
        {
            var payment = await store.PaymentAsync(paymentId, ct) ?? throw new NotFoundException("Payment not found.");
            var prior = await store.RefundByKeyAsync(request.IdempotencyKey, ct);
            if (prior is not null)
            {
                if (prior.PaymentId != paymentId || prior.Amount != payment.Amount || prior.Reason != request.Reason?.Trim()) throw new ConflictException("Idempotency key was used for another refund.");
                return prior.Id;
            }
            if (await store.PaymentReversedAsync(paymentId, ct)) throw new ConflictException("Payment has already been reversed.");
            var invoice = await store.InvoiceAsync(payment.InvoiceId, ct) ?? throw new NotFoundException("Invoice not found.");
            invoice.RecordRefund(payment.Amount);
            var reversal = new Refund(invoice.Id, payment.Amount, actorId, request.Reason, request.IdempotencyKey, paymentId);
            store.Add(reversal); await store.SaveAsync(ct); return reversal.Id;
        }, ct);
    }

    public Task<Guid> AdjustAsync(Guid invoiceId, InvoiceAdjustmentRequest request, Guid actorId, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(request);
        return store.InSerializableTransactionAsync(async () =>
        {
            var prior = await store.AdjustmentByKeyAsync(request.IdempotencyKey, ct);
            if (prior is not null)
            {
                if (prior.InvoiceId != invoiceId || prior.Kind != request.Kind || prior.Amount != request.Amount || prior.Reason != request.Reason?.Trim() || prior.ServiceItemId != request.ServiceItemId || prior.MedicineItemId != request.MedicineItemId)
                    throw new ConflictException("Idempotency key was used for another adjustment.");
                return prior.Id;
            }
            var invoice = await store.InvoiceAsync(invoiceId, ct) ?? throw new NotFoundException("Invoice not found.");
            var adjustment = new InvoiceAdjustment(invoiceId, request.ServiceItemId, request.MedicineItemId, request.Kind, request.Amount, actorId, request.Reason, request.IdempotencyKey);
            if (adjustment.ServiceItemId is Guid serviceItemId)
            {
                var net = await store.ServiceItemNetChargeAsync(invoiceId, serviceItemId, ct) ?? throw new NotFoundException("Invoice service item not found.");
                if (adjustment.Kind == InvoiceAdjustmentKind.Credit && adjustment.Amount > net) throw new ConflictException("Credit exceeds the service item balance.");
            }
            if (adjustment.MedicineItemId is Guid medicineItemId)
            {
                var net = await store.MedicineItemNetChargeAsync(invoiceId, medicineItemId, ct) ?? throw new NotFoundException("Invoice medicine item not found.");
                if (adjustment.Kind == InvoiceAdjustmentKind.Credit && adjustment.Amount > net) throw new ConflictException("Credit exceeds the medicine item balance.");
            }
            invoice.ApplyAdjustment(adjustment.Kind, adjustment.Amount);
            store.Add(adjustment); await store.SaveAsync(ct);
            return adjustment.Id;
        }, ct);
    }

    public async Task VoidAsync(Guid invoiceId, CancellationToken ct) => await store.InSerializableTransactionAsync(async () =>
    {
        var invoice = await store.InvoiceAsync(invoiceId, ct) ?? throw new NotFoundException("Invoice not found.");
        invoice.Void();
        await store.SaveAsync(ct);
        return true;
    }, ct);
}
