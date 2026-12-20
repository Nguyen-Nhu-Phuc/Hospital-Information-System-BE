using MediCore.Domain.Organization;
using MediCore.Domain.Visits;
using MediCore.Application.Visits;
using MediCore.Application.Pharmacy;
using MediCore.Domain.Pharmacy;
using MediCore.Application.Billing;
using MediCore.Contracts;
using MediCore.Domain.Billing;
using MediCore.Infrastructure;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace MediCore.IntegrationTests;

public sealed class SchemaTests
{
    private static string TestConnection()
    {
        var connection = Environment.GetEnvironmentVariable("ConnectionStrings__TestConnection");
        if (!string.IsNullOrWhiteSpace(connection)) return connection;
        var directory = new DirectoryInfo(Directory.GetCurrentDirectory());
        while (directory is not null)
        {
            var file = Path.Combine(directory.FullName, ".env.local");
            if (File.Exists(file))
            {
                var entry = File.ReadLines(file).FirstOrDefault(x => x.StartsWith("ConnectionStrings__TestConnection=", StringComparison.Ordinal));
                if (entry is not null) return entry[(entry.IndexOf('=') + 1)..];
                break;
            }
            directory = directory.Parent;
        }
        throw new InvalidOperationException("Set ConnectionStrings__TestConnection to a dedicated integration-test database.");
    }

    [Fact]
    public async Task Migrations_apply_and_unique_department_code_is_enforced()
    {
        var options = new DbContextOptionsBuilder<MediCoreDbContext>().UseSqlServer(TestConnection()).Options;
        await using var db = new MediCoreDbContext(options);
        await db.Database.MigrateAsync();
        var code = $"T{Guid.NewGuid():N}"[..20].ToUpperInvariant();
        var first = new Department(code, "Synthetic test department");
        db.Departments.Add(first);
        await db.SaveChangesAsync();
        Assert.True(await db.AuditLogs.AsNoTracking().AnyAsync(x => x.ResourceType == nameof(Department) && x.ResourceId == first.Id.ToString() && x.Action == "Added"));
        try
        {
            db.Departments.Add(new Department(code, "Synthetic duplicate department"));
            await Assert.ThrowsAsync<DbUpdateException>(() => db.SaveChangesAsync());
        }
        finally
        {
            db.ChangeTracker.Clear();
            db.Departments.Remove(first);
            await db.SaveChangesAsync();
        }
    }

    [Fact]
    public async Task Transaction_rollback_does_not_leave_department()
    {
        var options = new DbContextOptionsBuilder<MediCoreDbContext>().UseSqlServer(TestConnection()).Options;
        var code = $"R{Guid.NewGuid():N}"[..20].ToUpperInvariant();
        await using (var db = new MediCoreDbContext(options))
        {
            await db.Database.MigrateAsync();
            await using var transaction = await db.Database.BeginTransactionAsync();
            db.Departments.Add(new Department(code, "Synthetic rollback department"));
            await db.SaveChangesAsync();
            await transaction.RollbackAsync();
        }
        await using var check = new MediCoreDbContext(options);
        Assert.False(await check.Departments.AsNoTracking().AnyAsync(x => x.Code == code));
    }

    [Fact]
    public async Task Concurrent_check_ins_receive_distinct_queue_numbers()
    {
        var options = new DbContextOptionsBuilder<MediCoreDbContext>().UseSqlServer(TestConnection()).Options;
        Guid firstId, secondId, actorId;
        await using (var setup = new MediCoreDbContext(options))
        {
            await setup.Database.MigrateAsync();
            var suffix = Guid.NewGuid().ToString("N")[..10].ToUpperInvariant();
            var department = new Department("Q" + suffix, "Synthetic queue department");
            var patient = new Patient("Synthetic Queue Patient", new DateOnly(1990, 1, 1), PatientSex.Unknown, null, null);
            var employeeA = new Employee(department.Id, "A" + suffix, "Synthetic Doctor A", null);
            var employeeB = new Employee(department.Id, "B" + suffix, "Synthetic Doctor B", null);
            var doctorA = new DoctorProfile(employeeA.Id, "LA" + suffix, "General");
            var doctorB = new DoctorProfile(employeeB.Id, "LB" + suffix, "General");
            var actor = new StaffUser { Id = Guid.NewGuid(), UserName = "queue-" + suffix, Email = "queue-" + suffix + "@example.invalid", IsActive = true };
            actorId = actor.Id;
            var start = DateTimeOffset.UtcNow.AddMinutes(30);
            var first = new Appointment(patient.Id, department.Id, doctorA.Id, start, start.AddMinutes(30));
            var second = new Appointment(patient.Id, department.Id, doctorB.Id, start, start.AddMinutes(30));
            firstId = first.Id; secondId = second.Id;
            setup.AddRange(department, patient, employeeA, employeeB, doctorA, doctorB, actor, first, second);
            await setup.SaveChangesAsync();
        }
        async Task<int> CheckIn(Guid appointmentId)
        {
            await using var context = new MediCoreDbContext(options);
            var response = await new VisitService(new VisitStore(context)).CheckInAsync(appointmentId, actorId, CancellationToken.None);
            return response.QueueNumber ?? throw new InvalidOperationException("Missing queue number.");
        }
        var numbers = await Task.WhenAll(CheckIn(firstId), CheckIn(secondId));
        Assert.NotEqual(numbers[0], numbers[1]);
        await using var verify = new MediCoreDbContext(options);
        var encounterIds = await verify.Encounters.AsNoTracking().Where(e => e.AppointmentId == firstId || e.AppointmentId == secondId).Select(e => e.Id).ToListAsync();
        Assert.Equal(2, await verify.QueueTickets.AsNoTracking().CountAsync(x => encounterIds.Contains(x.EncounterId)));
    }

    [Fact]
    public async Task Appointment_and_notification_commit_together_for_assigned_doctor()
    {
        var options = new DbContextOptionsBuilder<MediCoreDbContext>().UseSqlServer(TestConnection()).Options;
        await using var db = new MediCoreDbContext(options);
        await db.Database.MigrateAsync();
        var suffix = Guid.NewGuid().ToString("N")[..10].ToUpperInvariant();
        var department = new Department("N" + suffix, "Synthetic notification department");
        var doctorUser = new StaffUser { Id = Guid.NewGuid(), UserName = "notify-" + suffix, Email = "notify-" + suffix + "@example.invalid", DepartmentId = department.Id };
        var employee = new Employee(department.Id, "N" + suffix, "Synthetic doctor", doctorUser.Id);
        var doctor = new DoctorProfile(employee.Id, "LN" + suffix, "General");
        var patient = new Patient("Synthetic Notification Patient", new DateOnly(1990, 1, 1), PatientSex.Unknown, null, null);
        db.AddRange(department, doctorUser, employee, doctor, patient);
        await db.SaveChangesAsync();
        var start = DateTimeOffset.UtcNow.AddDays(1);
        var appointment = new Appointment(patient.Id, department.Id, doctor.Id, start, start.AddMinutes(30));
        db.Appointments.Add(appointment);
        await db.SaveChangesAsync();
        Assert.True(await db.UserNotifications.AsNoTracking().AnyAsync(x => x.UserId == doctorUser.Id && x.Kind == "AppointmentScheduled" && x.ResourceId == appointment.Id));
    }

    [Fact]
    public async Task Concurrent_stock_reductions_cannot_make_batch_negative()
    {
        var options = new DbContextOptionsBuilder<MediCoreDbContext>().UseSqlServer(TestConnection()).Options;
        Guid batchId, actorId;
        await using (var setup = new MediCoreDbContext(options))
        {
            await setup.Database.MigrateAsync();
            var suffix = Guid.NewGuid().ToString("N")[..10].ToUpperInvariant();
            var actor = new StaffUser { Id = Guid.NewGuid(), UserName = "stock-" + suffix, Email = "stock-" + suffix + "@example.invalid" };
            var medicine = new Medicine("ST" + suffix, "Synthetic stock medicine", "tablet", "Test", 1);
            var batch = new MedicineBatch(medicine.Id, "B" + suffix, DateOnly.FromDateTime(DateTime.UtcNow.AddDays(30)));
            batch.ChangeStock(5);
            setup.AddRange(actor, medicine, batch, new InventoryMovement(batch.Id, InventoryMovementKind.Receipt, 5, actor.Id, "synthetic-test-receipt"));
            await setup.SaveChangesAsync();
            batchId = batch.Id; actorId = actor.Id;
        }
        async Task<bool> Reduce(string reference)
        {
            await using var context = new MediCoreDbContext(options);
            try
            {
                await new PharmacyService(new PharmacyStore(context)).ChangeStockAsync(batchId, -4, reference, actorId, CancellationToken.None);
                return true;
            }
            catch (Exception ex) when (ex is MediCore.Application.ConflictException or DbUpdateConcurrencyException or InvalidOperationException)
            {
                return false;
            }
        }
        var results = await Task.WhenAll(Reduce("synthetic-reduce-a"), Reduce("synthetic-reduce-b"));
        Assert.Single(results, x => x);
        await using var verify = new MediCoreDbContext(options);
        Assert.Equal(1, await verify.MedicineBatches.AsNoTracking().Where(x => x.Id == batchId).Select(x => x.QuantityOnHand).SingleAsync());
        Assert.Equal(1, await verify.InventoryMovements.AsNoTracking().CountAsync(x => x.BatchId == batchId && x.QuantityDelta == -4));
    }

    [Fact]
    public async Task Concurrent_payments_cannot_exceed_invoice_total()
    {
        var options = new DbContextOptionsBuilder<MediCoreDbContext>().UseSqlServer(TestConnection()).Options;
        Guid invoiceId, actorId;
        await using (var setup = new MediCoreDbContext(options))
        {
            await setup.Database.MigrateAsync();
            var suffix = Guid.NewGuid().ToString("N")[..10].ToUpperInvariant();
            var department = new Department("P" + suffix, "Synthetic payment department");
            var patient = new Patient("Synthetic Payment Patient", new DateOnly(1990, 1, 1), PatientSex.Unknown, null, null);
            var actor = new StaffUser { Id = Guid.NewGuid(), UserName = "payment-" + suffix, Email = "payment-" + suffix + "@example.invalid" };
            var encounter = new Encounter(patient.Id, department.Id, null, null);
            var invoice = new Invoice(encounter.Id);
            invoice.AddCharge(100m);
            setup.AddRange(department, patient, actor, encounter, invoice);
            await setup.SaveChangesAsync();
            invoiceId = invoice.Id; actorId = actor.Id;
        }
        async Task<bool> Pay(string key)
        {
            await using var context = new MediCoreDbContext(options);
            try
            {
                await new BillingService(new BillingStore(context)).PayAsync(invoiceId, new PaymentRequest(80m, PaymentMethod.Simulated, key), actorId, CancellationToken.None);
                return true;
            }
            catch (Exception ex) when (ex is MediCore.Application.ConflictException or DbUpdateConcurrencyException or InvalidOperationException)
            {
                return false;
            }
        }
        var results = await Task.WhenAll(Pay("synthetic-pay-a-" + invoiceId), Pay("synthetic-pay-b-" + invoiceId));
        Assert.Single(results, x => x);
        await using var verify = new MediCoreDbContext(options);
        Assert.Equal(80m, await verify.Invoices.AsNoTracking().Where(x => x.Id == invoiceId).Select(x => x.Paid).SingleAsync());
        Assert.Equal(1, await verify.Payments.AsNoTracking().CountAsync(x => x.InvoiceId == invoiceId));
    }

    [Fact]
    public async Task Concurrent_refunds_cannot_exceed_collected_amount()
    {
        var options = new DbContextOptionsBuilder<MediCoreDbContext>().UseSqlServer(TestConnection()).Options;
        Guid invoiceId, actorId;
        await using (var setup = new MediCoreDbContext(options))
        {
            await setup.Database.MigrateAsync();
            var suffix = Guid.NewGuid().ToString("N")[..10].ToUpperInvariant();
            var department = new Department("F" + suffix, "Synthetic refund department");
            var patient = new Patient("Synthetic Refund Patient", new DateOnly(1990, 1, 1), PatientSex.Unknown, null, null);
            var actor = new StaffUser { Id = Guid.NewGuid(), UserName = "refund-" + suffix, Email = "refund-" + suffix + "@example.invalid" };
            var encounter = new Encounter(patient.Id, department.Id, null, null);
            var invoice = new Invoice(encounter.Id);
            invoice.AddCharge(100m);
            invoice.RecordPayment(100m);
            setup.AddRange(department, patient, actor, encounter, invoice, new Payment(invoice.Id, 100m, PaymentMethod.Simulated, actor.Id, "synthetic-initial-" + suffix));
            await setup.SaveChangesAsync();
            invoiceId = invoice.Id; actorId = actor.Id;
        }
        async Task<bool> Refund(string key)
        {
            await using var context = new MediCoreDbContext(options);
            try
            {
                await new BillingService(new BillingStore(context)).RefundAsync(invoiceId, new RefundRequest(80m, "Synthetic correction", key), actorId, CancellationToken.None);
                return true;
            }
            catch (Exception ex) when (ex is MediCore.Application.ConflictException or DbUpdateConcurrencyException or InvalidOperationException)
            {
                return false;
            }
        }
        var results = await Task.WhenAll(Refund("synthetic-refund-a-" + invoiceId), Refund("synthetic-refund-b-" + invoiceId));
        Assert.Single(results, x => x);
        await using var verify = new MediCoreDbContext(options);
        Assert.Equal(80m, await verify.Invoices.AsNoTracking().Where(x => x.Id == invoiceId).Select(x => x.Refunded).SingleAsync());
        Assert.Equal(1, await verify.Refunds.AsNoTracking().CountAsync(x => x.InvoiceId == invoiceId));
    }

    [Fact]
    public async Task Paid_invoice_requires_full_refund_before_void_and_preserves_ledger()
    {
        var options = new DbContextOptionsBuilder<MediCoreDbContext>().UseSqlServer(TestConnection()).Options;
        Guid invoiceId, actorId;
        await using (var setup = new MediCoreDbContext(options))
        {
            await setup.Database.MigrateAsync();
            var suffix = Guid.NewGuid().ToString("N")[..10].ToUpperInvariant();
            var department = new Department("V" + suffix, "Synthetic void department");
            var patient = new Patient("Synthetic Void Patient", new DateOnly(1990, 1, 1), PatientSex.Unknown, null, null);
            var actor = new StaffUser { Id = Guid.NewGuid(), UserName = "void-" + suffix, Email = "void-" + suffix + "@example.invalid" };
            var encounter = new Encounter(patient.Id, department.Id, null, null);
            var invoice = new Invoice(encounter.Id);
            invoice.AddCharge(100m);
            invoice.RecordPayment(100m);
            setup.AddRange(department, patient, actor, encounter, invoice, new Payment(invoice.Id, 100m, PaymentMethod.Simulated, actor.Id, "synthetic-void-pay-" + suffix));
            await setup.SaveChangesAsync();
            invoiceId = invoice.Id; actorId = actor.Id;
        }
        await using (var context = new MediCoreDbContext(options))
        {
            var service = new BillingService(new BillingStore(context));
            await Assert.ThrowsAsync<InvalidOperationException>(() => service.VoidAsync(invoiceId, CancellationToken.None));
        }
        await using (var context = new MediCoreDbContext(options))
        {
            var service = new BillingService(new BillingStore(context));
            await service.RefundAsync(invoiceId, new RefundRequest(100m, "Synthetic full refund", "synthetic-void-refund-" + invoiceId), actorId, CancellationToken.None);
            await service.VoidAsync(invoiceId, CancellationToken.None);
        }
        await using var verify = new MediCoreDbContext(options);
        var state = await verify.Invoices.AsNoTracking().Where(x => x.Id == invoiceId).Select(x => new { x.Status, x.Paid, x.Refunded }).SingleAsync();
        Assert.Equal(InvoiceStatus.Voided, state.Status);
        Assert.Equal(100m, state.Paid);
        Assert.Equal(100m, state.Refunded);
        Assert.Equal(1, await verify.Payments.AsNoTracking().CountAsync(x => x.InvoiceId == invoiceId));
        Assert.Equal(1, await verify.Refunds.AsNoTracking().CountAsync(x => x.InvoiceId == invoiceId));
    }

    [Fact]
    public async Task Signed_medicines_are_billed_once_with_historical_price_snapshots()
    {
        var options = new DbContextOptionsBuilder<MediCoreDbContext>().UseSqlServer(TestConnection()).Options;
        Guid encounterId, firstItemId;
        await using (var setup = new MediCoreDbContext(options))
        {
            await setup.Database.MigrateAsync();
            var suffix = Guid.NewGuid().ToString("N")[..10].ToUpperInvariant();
            var department = new Department("M" + suffix, "Synthetic medicine billing department");
            var patient = new Patient("Synthetic Billed Patient", new DateOnly(1990, 1, 1), PatientSex.Unknown, null, null);
            var doctor = new StaffUser { Id = Guid.NewGuid(), UserName = "medbill-" + suffix, Email = "medbill-" + suffix + "@example.invalid" };
            var encounter = new Encounter(patient.Id, department.Id, null, null);
            var prescription = new Prescription(encounter.Id, doctor.Id);
            prescription.Sign(doctor.Id);
            var first = new Medicine("MA" + suffix, "Synthetic A", "tablet", "Test", 0);
            var second = new Medicine("MB" + suffix, "Synthetic B", "tablet", "Test", 0);
            var firstItem = new PrescriptionItem(prescription.Id, first.Id, "1 tablet", "oral", "daily", 5, 5);
            var secondItem = new PrescriptionItem(prescription.Id, second.Id, "1 tablet", "oral", "daily", 3, 3);
            var now = DateTimeOffset.UtcNow;
            setup.AddRange(department, patient, doctor, encounter, prescription, first, second, firstItem, secondItem,
                new MedicinePrice(first.Id, 1000m, now.AddDays(-1), now.AddDays(1)),
                new MedicinePrice(second.Id, 2000m, now.AddDays(-1), null),
                new MedicinePrice(first.Id, 3000m, now.AddDays(1), null));
            await setup.SaveChangesAsync();
            encounterId = encounter.Id; firstItemId = firstItem.Id;
        }
        Guid invoiceId;
        await using (var context = new MediCoreDbContext(options))
        {
            var billing = new BillingService(new BillingStore(context));
            invoiceId = await billing.CreateInvoiceAsync(new InvoiceCreateRequest(encounterId, []), CancellationToken.None);
            await Assert.ThrowsAsync<MediCore.Application.ConflictException>(() => billing.CreateInvoiceAsync(new InvoiceCreateRequest(encounterId, []), CancellationToken.None));
        }
        await using var verify = new MediCoreDbContext(options);
        Assert.Equal(11000m, await verify.Invoices.AsNoTracking().Where(x => x.Id == invoiceId).Select(x => x.Total).SingleAsync());
        var charges = await verify.InvoiceMedicineItems.AsNoTracking().Where(x => x.InvoiceId == invoiceId).ToListAsync();
        Assert.Equal(2, charges.Count);
        Assert.Equal(1000m, Assert.Single(charges, x => x.PrescriptionItemId == firstItemId).UnitPrice);
        Assert.Equal(2, await verify.InvoiceMedicineItems.AsNoTracking().CountAsync(x => x.InvoiceId == invoiceId));
    }

    [Fact]
    public async Task Concurrent_credits_cannot_reduce_total_below_collected_balance()
    {
        var options = new DbContextOptionsBuilder<MediCoreDbContext>().UseSqlServer(TestConnection()).Options;
        Guid invoiceId, actorId;
        await using (var setup = new MediCoreDbContext(options))
        {
            await setup.Database.MigrateAsync();
            var suffix = Guid.NewGuid().ToString("N")[..10].ToUpperInvariant();
            var department = new Department("C" + suffix, "Synthetic credit department");
            var patient = new Patient("Synthetic Credit Patient", new DateOnly(1990, 1, 1), PatientSex.Unknown, null, null);
            var actor = new StaffUser { Id = Guid.NewGuid(), UserName = "credit-" + suffix, Email = "credit-" + suffix + "@example.invalid" };
            var encounter = new Encounter(patient.Id, department.Id, null, null);
            var invoice = new Invoice(encounter.Id);
            invoice.AddCharge(100m);
            invoice.RecordPayment(20m);
            setup.AddRange(department, patient, actor, encounter, invoice, new Payment(invoice.Id, 20m, PaymentMethod.Simulated, actor.Id, "synthetic-credit-pay-" + suffix));
            await setup.SaveChangesAsync(); invoiceId = invoice.Id; actorId = actor.Id;
        }
        async Task<bool> Credit(string key)
        {
            await using var context = new MediCoreDbContext(options);
            try
            {
                await new BillingService(new BillingStore(context)).AdjustAsync(invoiceId, new InvoiceAdjustmentRequest(InvoiceAdjustmentKind.Credit, 60m, "Synthetic correction", key, null, null), actorId, CancellationToken.None);
                return true;
            }
            catch (Exception ex) when (ex is MediCore.Application.ConflictException or DbUpdateConcurrencyException or InvalidOperationException)
            {
                return false;
            }
        }
        var results = await Task.WhenAll(Credit("synthetic-credit-a-" + invoiceId), Credit("synthetic-credit-b-" + invoiceId));
        Assert.Single(results, x => x);
        await using var verify = new MediCoreDbContext(options);
        Assert.Equal(40m, await verify.Invoices.AsNoTracking().Where(x => x.Id == invoiceId).Select(x => x.Total).SingleAsync());
        Assert.Equal(1, await verify.InvoiceAdjustments.AsNoTracking().CountAsync(x => x.InvoiceId == invoiceId));
    }

    [Fact]
    public async Task Concurrent_payment_reversals_preserve_one_original_payment_and_one_refund()
    {
        var options = new DbContextOptionsBuilder<MediCoreDbContext>().UseSqlServer(TestConnection()).Options;
        Guid paymentId, invoiceId, actorId;
        await using (var setup = new MediCoreDbContext(options))
        {
            await setup.Database.MigrateAsync();
            var suffix = Guid.NewGuid().ToString("N")[..10].ToUpperInvariant();
            var department = new Department("Z" + suffix, "Synthetic reversal department");
            var patient = new Patient("Synthetic Reversal Patient", new DateOnly(1990, 1, 1), PatientSex.Unknown, null, null);
            var actor = new StaffUser { Id = Guid.NewGuid(), UserName = "reverse-" + suffix, Email = "reverse-" + suffix + "@example.invalid" };
            var encounter = new Encounter(patient.Id, department.Id, null, null);
            var invoice = new Invoice(encounter.Id);
            invoice.AddCharge(100m); invoice.RecordPayment(100m);
            var payment = new Payment(invoice.Id, 100m, PaymentMethod.Simulated, actor.Id, "synthetic-reversal-pay-" + suffix);
            setup.AddRange(department, patient, actor, encounter, invoice, payment);
            await setup.SaveChangesAsync(); paymentId = payment.Id; invoiceId = invoice.Id; actorId = actor.Id;
        }
        async Task<bool> Reverse(string key)
        {
            await using var context = new MediCoreDbContext(options);
            try
            {
                await new BillingService(new BillingStore(context)).ReversePaymentAsync(paymentId, new PaymentReversalRequest("Synthetic correction", key), actorId, CancellationToken.None);
                return true;
            }
            catch (Exception ex) when (ex is MediCore.Application.ConflictException or DbUpdateConcurrencyException or InvalidOperationException)
            {
                return false;
            }
        }
        var results = await Task.WhenAll(Reverse("synthetic-reversal-a-" + paymentId), Reverse("synthetic-reversal-b-" + paymentId));
        Assert.Single(results, x => x);
        await using var verify = new MediCoreDbContext(options);
        Assert.Equal(100m, await verify.Invoices.AsNoTracking().Where(x => x.Id == invoiceId).Select(x => x.Refunded).SingleAsync());
        Assert.Equal(1, await verify.Refunds.AsNoTracking().CountAsync(x => x.PaymentId == paymentId));
        Assert.Equal(1, await verify.Payments.AsNoTracking().CountAsync(x => x.Id == paymentId));
    }

    [Fact]
    public async Task Billed_prescription_cancellation_rolls_back_when_payment_requires_refund()
    {
        var options = new DbContextOptionsBuilder<MediCoreDbContext>().UseSqlServer(TestConnection()).Options;
        Guid prescriptionId, invoiceId, actorId;
        await using (var setup = new MediCoreDbContext(options))
        {
            await setup.Database.MigrateAsync();
            var suffix = Guid.NewGuid().ToString("N")[..10].ToUpperInvariant();
            var department = new Department("X" + suffix, "Synthetic cancellation department");
            var patient = new Patient("Synthetic Cancellation Patient", new DateOnly(1990, 1, 1), PatientSex.Unknown, null, null);
            var doctorUser = new StaffUser { Id = Guid.NewGuid(), UserName = "cancel-" + suffix, Email = "cancel-" + suffix + "@example.invalid" };
            var employee = new Employee(department.Id, "X" + suffix, "Synthetic Doctor", doctorUser.Id);
            var doctor = new DoctorProfile(employee.Id, "LX" + suffix, "General");
            var encounter = new Encounter(patient.Id, department.Id, doctor.Id, null);
            var prescription = new Prescription(encounter.Id, doctorUser.Id); prescription.Sign(doctorUser.Id);
            var medicine = new Medicine("CX" + suffix, "Synthetic cancellation medicine", "tablet", "Test", 0);
            var item = new PrescriptionItem(prescription.Id, medicine.Id, "1 tablet", "oral", "daily", 1, 1);
            var invoice = new Invoice(encounter.Id); invoice.AddCharge(100m); invoice.RecordPayment(100m);
            setup.AddRange(department, patient, doctorUser, employee, doctor, encounter, prescription, medicine, item, invoice,
                new InvoiceMedicineItem(invoice.Id, item.Id, medicine.Id, medicine.Name, 1, 100m),
                new Payment(invoice.Id, 100m, PaymentMethod.Simulated, doctorUser.Id, "synthetic-cancel-pay-" + suffix));
            await setup.SaveChangesAsync(); prescriptionId = prescription.Id; invoiceId = invoice.Id; actorId = doctorUser.Id;
        }
        await using (var context = new MediCoreDbContext(options))
        {
            var service = new PharmacyService(new PharmacyStore(context));
            await Assert.ThrowsAsync<InvalidOperationException>(() => service.CancelAsync(prescriptionId, new PrescriptionCancelRequest("Synthetic correction", "synthetic-cancel-" + prescriptionId), actorId, CancellationToken.None));
        }
        await using var verify = new MediCoreDbContext(options);
        Assert.Equal(PrescriptionStatus.Signed, await verify.Prescriptions.AsNoTracking().Where(x => x.Id == prescriptionId).Select(x => x.Status).SingleAsync());
        Assert.Equal(100m, await verify.Invoices.AsNoTracking().Where(x => x.Id == invoiceId).Select(x => x.Total).SingleAsync());
        Assert.Equal(0, await verify.PrescriptionCancellations.AsNoTracking().CountAsync(x => x.PrescriptionId == prescriptionId));
        Assert.Equal(0, await verify.InvoiceAdjustments.AsNoTracking().CountAsync(x => x.InvoiceId == invoiceId));
    }
}
