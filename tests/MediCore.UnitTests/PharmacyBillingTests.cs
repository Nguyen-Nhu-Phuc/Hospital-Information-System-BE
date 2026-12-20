using MediCore.Domain.Billing;
using MediCore.Domain.Pharmacy;
using Xunit;

namespace MediCore.UnitTests;

public sealed class PharmacyBillingTests
{
    [Fact]
    public void Batch_never_goes_negative()
    {
        var batch = new MedicineBatch(Guid.NewGuid(), "B-1", DateOnly.FromDateTime(DateTime.UtcNow.AddDays(30)));
        batch.ChangeStock(3);
        Assert.Throws<InvalidOperationException>(() => batch.ChangeStock(-4));
        Assert.Equal(3, batch.QuantityOnHand);
    }

    [Fact]
    public void Prescription_requires_signing_and_limits_dispensing()
    {
        var doctor = Guid.NewGuid();
        var prescription = new Prescription(Guid.NewGuid(), doctor);
        Assert.Throws<InvalidOperationException>(() => prescription.MarkDispensed(false));
        Assert.Throws<InvalidOperationException>(() => prescription.Sign(Guid.NewGuid()));
        prescription.Sign(doctor);
        var item = new PrescriptionItem(prescription.Id, Guid.NewGuid(), "1 tablet", "oral", "daily", 5, 5);
        item.Dispense(3);
        Assert.Throws<InvalidOperationException>(() => item.Dispense(3));
        prescription.MarkDispensed(false);
        Assert.Equal(PrescriptionStatus.PartiallyDispensed, prescription.Status);
        item.ReverseDispense(3);
        prescription.MarkAfterReversal(false);
        Assert.Equal(PrescriptionStatus.Signed, prescription.Status);
        Assert.Equal(0, item.DispensedQuantity);
    }

    [Fact]
    public void Invoice_tracks_payments_refunds_and_outstanding_balance()
    {
        var invoice = new Invoice(Guid.NewGuid());
        invoice.AddCharge(100000m);
        invoice.RecordPayment(40000m);
        Assert.Equal(InvoiceStatus.PartiallyPaid, invoice.Status);
        Assert.Throws<InvalidOperationException>(() => invoice.RecordPayment(70000m));
        invoice.RecordRefund(10000m);
        Assert.Equal(30000m, invoice.Paid - invoice.Refunded);
        Assert.Throws<InvalidOperationException>(() => invoice.Void());
    }

    [Fact]
    public void Medicine_charge_snapshots_quantity_and_price_and_rejects_invalid_values()
    {
        var invoiceId = Guid.NewGuid();
        var item = new InvoiceMedicineItem(invoiceId, Guid.NewGuid(), Guid.NewGuid(), "Synthetic medicine", 5, 1000m);
        Assert.Equal(5000m, item.Total);
        Assert.Throws<ArgumentException>(() => new InvoiceMedicineItem(invoiceId, Guid.NewGuid(), Guid.NewGuid(), "Synthetic", 0, 1000m));
        Assert.Throws<ArgumentException>(() => new InvoiceMedicineItem(invoiceId, Guid.NewGuid(), Guid.NewGuid(), "Synthetic", 1, 0m));
        Assert.Throws<ArgumentException>(() => new MedicinePrice(Guid.NewGuid(), 1.001m, DateTimeOffset.UtcNow, null));
    }

    [Fact]
    public void Adjustments_preserve_paid_balance_and_recalculate_status()
    {
        var invoice = new Invoice(Guid.NewGuid());
        invoice.AddCharge(100m);
        invoice.RecordPayment(80m);
        invoice.ApplyAdjustment(InvoiceAdjustmentKind.Debit, 20m);
        Assert.Equal(120m, invoice.Total);
        Assert.Throws<InvalidOperationException>(() => invoice.ApplyAdjustment(InvoiceAdjustmentKind.Credit, 41m));
        invoice.ApplyAdjustment(InvoiceAdjustmentKind.Credit, 40m);
        Assert.Equal(80m, invoice.Total);
        Assert.Equal(InvoiceStatus.Paid, invoice.Status);
        Assert.Throws<ArgumentException>(() => new InvoiceAdjustment(invoice.Id, null, null, InvoiceAdjustmentKind.Debit, 0m, Guid.NewGuid(), "Synthetic correction", "key"));
    }

    [Fact]
    public void Prescription_quantity_amendment_preserves_dispensed_floor()
    {
        var item = new PrescriptionItem(Guid.NewGuid(), Guid.NewGuid(), "1 tablet", "oral", "daily", 5, 5);
        item.Dispense(3);
        Assert.Throws<InvalidOperationException>(() => item.AmendQuantity(2));
        Assert.Throws<InvalidOperationException>(() => item.AmendQuantity(5));
        item.AmendQuantity(4);
        Assert.Equal(4, item.Quantity);
        Assert.Equal(3, item.DispensedQuantity);
    }
}
