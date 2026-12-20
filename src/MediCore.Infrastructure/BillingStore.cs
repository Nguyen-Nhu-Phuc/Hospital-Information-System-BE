using System.Data;
using MediCore.Application;
using MediCore.Application.Billing;
using MediCore.Domain.Billing;
using MediCore.Domain.Laboratory;
using MediCore.Domain.Radiology;
using MediCore.Domain.Pharmacy;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;

namespace MediCore.Infrastructure;

public sealed class BillingStore(MediCoreDbContext db) : IBillingStore
{
    public Task<bool> EncounterExistsAsync(Guid id, CancellationToken ct) => db.Encounters.AnyAsync(x => x.Id == id, ct);
    public Task<bool> InvoiceExistsForEncounterAsync(Guid encounterId, CancellationToken ct) => db.Invoices.AnyAsync(x => x.EncounterId == encounterId, ct);
    public Task<PricedService?> CurrentPriceAsync(Guid serviceId, DateTimeOffset now, CancellationToken ct) =>
        (from service in db.Services join price in db.ServicePrices on service.Id equals price.ServiceId where service.Id == serviceId && service.IsActive && price.EffectiveFrom <= now && (price.EffectiveTo == null || price.EffectiveTo > now) orderby price.EffectiveFrom descending select new PricedService(service.Id, service.Name, price.Amount)).FirstOrDefaultAsync(ct);
    public async Task<IReadOnlyList<Guid>> OrderedServiceIdsAsync(Guid encounterId, CancellationToken ct)
    {
        var lab = await (from order in db.LabOrders join item in db.LabOrderItems on order.Id equals item.LabOrderId join test in db.LabTests on item.LabTestId equals test.Id where order.EncounterId == encounterId && order.Status != LabOrderStatus.Cancelled && test.BillingServiceId != null select test.BillingServiceId).ToListAsync(ct);
        var imaging = await (from order in db.ImagingOrders join item in db.ImagingOrderItems on order.Id equals item.ImagingOrderId join service in db.ImagingServices on item.ImagingServiceId equals service.Id where order.EncounterId == encounterId && order.Status != ImagingStatus.Cancelled && service.BillingServiceId != null select service.BillingServiceId).ToListAsync(ct);
        return lab.Concat(imaging).Where(x => x.HasValue).Select(x => x.GetValueOrDefault()).ToList();
    }
    public async Task<IReadOnlyList<PrescribedMedicine>> PrescribedMedicinesAsync(Guid encounterId, DateTimeOffset now, CancellationToken ct)
    {
        return await (from prescription in db.Prescriptions.AsNoTracking()
                          join item in db.PrescriptionItems.AsNoTracking() on prescription.Id equals item.PrescriptionId
                          join medicine in db.Medicines.AsNoTracking() on item.MedicineId equals medicine.Id
                          where prescription.EncounterId == encounterId && prescription.Status != PrescriptionStatus.Draft && prescription.Status != PrescriptionStatus.Cancelled
                          select new PrescribedMedicine(item.Id, item.MedicineId, medicine.Name, item.Quantity,
                              db.MedicinePrices.Where(price => price.MedicineId == item.MedicineId && price.EffectiveFrom <= now && (price.EffectiveTo == null || price.EffectiveTo > now)).OrderByDescending(price => price.EffectiveFrom).Select(price => (decimal?)price.Amount).FirstOrDefault())).ToListAsync(ct);
    }
    public Task<Invoice?> InvoiceAsync(Guid id, CancellationToken ct) => db.Invoices.SingleOrDefaultAsync(x => x.Id == id, ct);
    public Task<Payment?> PaymentByKeyAsync(string key, CancellationToken ct) => db.Payments.SingleOrDefaultAsync(x => x.IdempotencyKey == key, ct);
    public Task<Payment?> PaymentAsync(Guid id, CancellationToken ct) => db.Payments.SingleOrDefaultAsync(x => x.Id == id, ct);
    public Task<bool> PaymentReversedAsync(Guid paymentId, CancellationToken ct) => db.Refunds.AnyAsync(x => x.PaymentId == paymentId, ct);
    public Task<Refund?> RefundByKeyAsync(string key, CancellationToken ct) => db.Refunds.SingleOrDefaultAsync(x => x.IdempotencyKey == key, ct);
    public Task<InvoiceAdjustment?> AdjustmentByKeyAsync(string key, CancellationToken ct) => db.InvoiceAdjustments.SingleOrDefaultAsync(x => x.IdempotencyKey == key, ct);
    public async Task<decimal?> ServiceItemNetChargeAsync(Guid invoiceId, Guid itemId, CancellationToken ct)
    {
        var original = await db.InvoiceItems.Where(x => x.InvoiceId == invoiceId && x.Id == itemId).Select(x => (decimal?)(x.Quantity * x.UnitPrice)).SingleOrDefaultAsync(ct);
        if (original is null) return null;
        var changes = await db.InvoiceAdjustments.Where(x => x.ServiceItemId == itemId).SumAsync(x => (decimal?)(x.Kind == InvoiceAdjustmentKind.Debit ? x.Amount : -x.Amount), ct) ?? 0m;
        return original + changes;
    }
    public async Task<decimal?> MedicineItemNetChargeAsync(Guid invoiceId, Guid itemId, CancellationToken ct)
    {
        var original = await db.InvoiceMedicineItems.Where(x => x.InvoiceId == invoiceId && x.Id == itemId).Select(x => (decimal?)(x.Quantity * x.UnitPrice)).SingleOrDefaultAsync(ct);
        if (original is null) return null;
        var changes = await db.InvoiceAdjustments.Where(x => x.MedicineItemId == itemId).SumAsync(x => (decimal?)(x.Kind == InvoiceAdjustmentKind.Debit ? x.Amount : -x.Amount), ct) ?? 0m;
        return original + changes;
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
            throw new ConflictException("Concurrent billing request conflict. Please retry.");
        }
    }
    public void Add<T>(T entity) where T : class => db.Add(entity);
    public Task SaveAsync(CancellationToken ct) => db.SaveChangesAsync(ct);
}
