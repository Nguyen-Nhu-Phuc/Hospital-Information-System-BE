using MediCore.Domain.Organization;
using MediCore.Domain.Visits;
using MediCore.Domain.Clinical;
using MediCore.Domain.Pharmacy;
using MediCore.Domain.Billing;
using MediCore.Domain.Helpdesk;
using MediCore.Domain.Laboratory;
using MediCore.Domain.Radiology;
using MediCore.Domain.Notifications;
using MediCore.Application;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Identity.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore;

namespace MediCore.Infrastructure;

public sealed class StaffUser : IdentityUser<Guid>
{
    public bool IsActive { get; set; } = true;
    public Guid? DepartmentId { get; set; }
}

public sealed class RefreshSession
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid UserId { get; set; }
    public string TokenHash { get; set; } = "";
    public DateTimeOffset ExpiresAt { get; set; }
    public DateTimeOffset? RevokedAt { get; set; }
    public Guid FamilyId { get; set; }
}

public sealed class AuditLog
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid? ActorId { get; set; }
    public string Action { get; set; } = "";
    public string ResourceType { get; set; } = "";
    public string? ResourceId { get; set; }
    public string Outcome { get; set; } = "";
    public string CorrelationId { get; set; } = "";
    public DateTimeOffset OccurredAt { get; set; } = DateTimeOffset.UtcNow;
}

public sealed class MediCoreDbContext(DbContextOptions<MediCoreDbContext> options, IAuditContext? auditContext = null) : IdentityDbContext<StaffUser, IdentityRole<Guid>, Guid>(options)
{
    public DbSet<Department> Departments => Set<Department>();
    public DbSet<Employee> Employees => Set<Employee>();
    public DbSet<Service> Services => Set<Service>();
    public DbSet<ServicePrice> ServicePrices => Set<ServicePrice>();
    public DbSet<DoctorProfile> DoctorProfiles => Set<DoctorProfile>();
    public DbSet<RefreshSession> RefreshSessions => Set<RefreshSession>();
    public DbSet<AuditLog> AuditLogs => Set<AuditLog>();
    public DbSet<Permission> Permissions => Set<Permission>();
    public DbSet<RolePermission> RolePermissions => Set<RolePermission>();
    public DbSet<Patient> Patients => Set<Patient>();
    public DbSet<PatientContact> PatientContacts => Set<PatientContact>();
    public DbSet<PatientInsurance> PatientInsurance => Set<PatientInsurance>();
    public DbSet<Appointment> Appointments => Set<Appointment>();
    public DbSet<Encounter> Encounters => Set<Encounter>();
    public DbSet<QueueTicket> QueueTickets => Set<QueueTicket>();
    public DbSet<EncounterStatusHistory> EncounterStatusHistory => Set<EncounterStatusHistory>();
    public DbSet<VitalSign> VitalSigns => Set<VitalSign>();
    public DbSet<MedicalRecord> MedicalRecords => Set<MedicalRecord>();
    public DbSet<MedicalRecordVersion> MedicalRecordVersions => Set<MedicalRecordVersion>();
    public DbSet<Icd10Code> Icd10Codes => Set<Icd10Code>();
    public DbSet<Diagnosis> Diagnoses => Set<Diagnosis>();
    public DbSet<Allergy> Allergies => Set<Allergy>();
    public DbSet<Medicine> Medicines => Set<Medicine>();
    public DbSet<MedicinePrice> MedicinePrices => Set<MedicinePrice>();
    public DbSet<MedicineBatch> MedicineBatches => Set<MedicineBatch>();
    public DbSet<InventoryMovement> InventoryMovements => Set<InventoryMovement>();
    public DbSet<Prescription> Prescriptions => Set<Prescription>();
    public DbSet<PrescriptionCancellation> PrescriptionCancellations => Set<PrescriptionCancellation>();
    public DbSet<PrescriptionAmendment> PrescriptionAmendments => Set<PrescriptionAmendment>();
    public DbSet<PrescriptionItem> PrescriptionItems => Set<PrescriptionItem>();
    public DbSet<DispensingRecord> DispensingRecords => Set<DispensingRecord>();
    public DbSet<DispenseCommand> DispenseCommands => Set<DispenseCommand>();
    public DbSet<DispensingReversal> DispensingReversals => Set<DispensingReversal>();
    public DbSet<Invoice> Invoices => Set<Invoice>();
    public DbSet<InvoiceItem> InvoiceItems => Set<InvoiceItem>();
    public DbSet<InvoiceMedicineItem> InvoiceMedicineItems => Set<InvoiceMedicineItem>();
    public DbSet<InvoiceAdjustment> InvoiceAdjustments => Set<InvoiceAdjustment>();
    public DbSet<Payment> Payments => Set<Payment>();
    public DbSet<Refund> Refunds => Set<Refund>();
    public DbSet<SupportTicket> SupportTickets => Set<SupportTicket>();
    public DbSet<TicketComment> TicketComments => Set<TicketComment>();
    public DbSet<LabTest> LabTests => Set<LabTest>();
    public DbSet<LabOrder> LabOrders => Set<LabOrder>();
    public DbSet<LabOrderItem> LabOrderItems => Set<LabOrderItem>();
    public DbSet<LabResultAmendment> LabResultAmendments => Set<LabResultAmendment>();
    public DbSet<ImagingService> ImagingServices => Set<ImagingService>();
    public DbSet<ImagingOrder> ImagingOrders => Set<ImagingOrder>();
    public DbSet<ImagingOrderItem> ImagingOrderItems => Set<ImagingOrderItem>();
    public DbSet<ImagingReport> ImagingReports => Set<ImagingReport>();
    public DbSet<ImagingReportAmendment> ImagingReportAmendments => Set<ImagingReportAmendment>();
    public DbSet<ImagingAttachment> ImagingAttachments => Set<ImagingAttachment>();
    public DbSet<UserNotification> UserNotifications => Set<UserNotification>();

    public override async Task<int> SaveChangesAsync(CancellationToken cancellationToken = default)
    {
        await AddWorkflowNotificationsAsync(cancellationToken);
        var changes = ChangeTracker.Entries()
            .Where(x => x.Entity is not AuditLog && x.State is EntityState.Added or EntityState.Modified or EntityState.Deleted)
            .ToList();
        if (ChangeTracker.Entries<AuditLog>().Any(x => x.State is EntityState.Modified or EntityState.Deleted))
            throw new InvalidOperationException("Audit events are append-only.");
        if (ChangeTracker.Entries<InventoryMovement>().Any(x => x.State is EntityState.Modified or EntityState.Deleted) ||
            ChangeTracker.Entries<DispensingRecord>().Any(x => x.State is EntityState.Modified or EntityState.Deleted) ||
            ChangeTracker.Entries<DispenseCommand>().Any(x => x.State is EntityState.Modified or EntityState.Deleted) ||
            ChangeTracker.Entries<DispensingReversal>().Any(x => x.State is EntityState.Modified or EntityState.Deleted) ||
            ChangeTracker.Entries<PrescriptionCancellation>().Any(x => x.State is EntityState.Modified or EntityState.Deleted) ||
            ChangeTracker.Entries<PrescriptionAmendment>().Any(x => x.State is EntityState.Modified or EntityState.Deleted) ||
            ChangeTracker.Entries<Payment>().Any(x => x.State is EntityState.Modified or EntityState.Deleted) ||
            ChangeTracker.Entries<Refund>().Any(x => x.State is EntityState.Modified or EntityState.Deleted))
            throw new InvalidOperationException("Inventory and financial ledger entries are append-only.");
        if (ChangeTracker.Entries<InvoiceMedicineItem>().Any(x => x.State is EntityState.Modified or EntityState.Deleted) ||
            ChangeTracker.Entries<MedicinePrice>().Any(x => x.State is EntityState.Modified or EntityState.Deleted) ||
            ChangeTracker.Entries<InvoiceAdjustment>().Any(x => x.State is EntityState.Modified or EntityState.Deleted))
            throw new InvalidOperationException("Historical medicine prices and charges are append-only.");
        foreach (var entry in changes)
        {
            var key = entry.Metadata.FindPrimaryKey();
            var resourceId = key is null ? null : string.Join(",", key.Properties.Select(x => entry.Property(x.Name).CurrentValue?.ToString()));
            AuditLogs.Add(new AuditLog
            {
                ActorId = auditContext?.ActorId,
                Action = entry.State.ToString(),
                ResourceType = entry.Metadata.ClrType.Name,
                ResourceId = resourceId,
                Outcome = "Success",
                CorrelationId = auditContext?.CorrelationId ?? "system"
            });
        }
        return await base.SaveChangesAsync(cancellationToken);
    }

    private async Task AddWorkflowNotificationsAsync(CancellationToken ct)
    {
        foreach (var entry in ChangeTracker.Entries<Appointment>().Where(x => x.State == EntityState.Added).ToList())
        {
            var doctorId = entry.Entity.DoctorProfileId;
            var recipient = await (from doctor in DoctorProfiles join employee in Employees on doctor.EmployeeId equals employee.Id where doctor.Id == doctorId select employee.UserId).SingleOrDefaultAsync(ct);
            if (recipient is Guid userId) UserNotifications.Add(new UserNotification(userId, "AppointmentScheduled", "Appointment", entry.Entity.Id));
        }
        foreach (var entry in ChangeTracker.Entries<Encounter>().Where(x => x.State == EntityState.Added && x.Entity.DoctorProfileId != null).ToList())
        {
            var doctorId = entry.Entity.DoctorProfileId;
            var recipient = await (from doctor in DoctorProfiles join employee in Employees on doctor.EmployeeId equals employee.Id where doctor.Id == doctorId select employee.UserId).SingleOrDefaultAsync(ct);
            if (recipient is Guid userId) UserNotifications.Add(new UserNotification(userId, "QueueCheckIn", "Encounter", entry.Entity.Id));
        }
        foreach (var entry in ChangeTracker.Entries<LabOrder>().Where(x => x.State == EntityState.Modified && x.Entity.Status == LabOrderStatus.Verified).ToList())
            UserNotifications.Add(new UserNotification(entry.Entity.OrderedBy, "LabResultVerified", "LabOrder", entry.Entity.Id));
        foreach (var entry in ChangeTracker.Entries<ImagingOrder>().Where(x => x.State == EntityState.Modified && x.Entity.Status == ImagingStatus.Verified).ToList())
            UserNotifications.Add(new UserNotification(entry.Entity.OrderedBy, "ImagingReportVerified", "ImagingOrder", entry.Entity.Id));
        foreach (var entry in ChangeTracker.Entries<SupportTicket>().Where(x => x.State is EntityState.Added or EntityState.Modified).ToList())
        {
            var ticket = entry.Entity;
            if (entry.State == EntityState.Modified)
            {
                UserNotifications.Add(new UserNotification(ticket.RequesterId, "HelpdeskUpdated", "SupportTicket", ticket.Id));
                if (ticket.AssignedToId is Guid assigned && assigned != ticket.RequesterId) UserNotifications.Add(new UserNotification(assigned, "HelpdeskUpdated", "SupportTicket", ticket.Id));
            }
            else
            {
                var itRoleIds = await Roles.Where(x => x.Name == "ITSupport").Select(x => x.Id).ToListAsync(ct);
                var recipients = await (from grant in UserRoles join user in Users on grant.UserId equals user.Id where itRoleIds.Contains(grant.RoleId) && user.IsActive select user.Id).Distinct().ToListAsync(ct);
                foreach (var recipient in recipients) UserNotifications.Add(new UserNotification(recipient, "HelpdeskOpened", "SupportTicket", ticket.Id));
            }
        }
        foreach (var entry in ChangeTracker.Entries<MedicineBatch>().Where(x => x.State == EntityState.Modified).ToList())
        {
            var batch = entry.Entity;
            var reorderLevel = await Medicines.Where(x => x.Id == batch.MedicineId).Select(x => x.ReorderLevel).SingleOrDefaultAsync(ct);
            var today = DateOnly.FromDateTime(DateTime.UtcNow);
            if (batch.QuantityOnHand > reorderLevel && batch.ExpiresOn > today.AddDays(30)) continue;
            var pharmacistRoleIds = await Roles.Where(x => x.Name == "Pharmacist").Select(x => x.Id).ToListAsync(ct);
            var recipients = await (from grant in UserRoles join user in Users on grant.UserId equals user.Id where pharmacistRoleIds.Contains(grant.RoleId) && user.IsActive select user.Id).Distinct().ToListAsync(ct);
            foreach (var recipient in recipients) UserNotifications.Add(new UserNotification(recipient, batch.ExpiresOn <= today.AddDays(30) ? "BatchExpiring" : "LowStock", "MedicineBatch", batch.Id));
        }
    }

    protected override void OnModelCreating(ModelBuilder builder)
    {
        base.OnModelCreating(builder);
        builder.Entity<Department>(e => { e.ToTable("Departments"); e.HasKey(x => x.Id); e.Property(x => x.Code).HasMaxLength(20).IsRequired(); e.HasIndex(x => x.Code).IsUnique(); e.Property(x => x.Name).HasMaxLength(200).IsRequired(); e.Property(x => x.RowVersion).IsRowVersion(); });
        builder.Entity<Employee>(e => { e.ToTable("Employees"); e.HasKey(x => x.Id); e.Property(x => x.Code).HasMaxLength(20).IsRequired(); e.HasIndex(x => x.Code).IsUnique(); e.Property(x => x.FullName).HasMaxLength(200).IsRequired(); e.HasOne<Department>().WithMany().HasForeignKey(x => x.DepartmentId).OnDelete(DeleteBehavior.Restrict); e.HasOne<StaffUser>().WithMany().HasForeignKey(x => x.UserId).OnDelete(DeleteBehavior.Restrict); });
        builder.Entity<Service>(e => { e.ToTable("Services"); e.HasKey(x => x.Id); e.Property(x => x.Code).HasMaxLength(20).IsRequired(); e.HasIndex(x => x.Code).IsUnique(); e.Property(x => x.Name).HasMaxLength(200).IsRequired(); });
        builder.Entity<ServicePrice>(e => { e.ToTable("ServicePrices"); e.HasKey(x => x.Id); e.Property(x => x.Amount).HasPrecision(18, 2); e.HasIndex(x => new { x.ServiceId, x.EffectiveFrom }).IsUnique(); e.HasOne<Service>().WithMany().HasForeignKey(x => x.ServiceId).OnDelete(DeleteBehavior.Restrict); });
        builder.Entity<DoctorProfile>(e => { e.ToTable("DoctorProfiles"); e.HasKey(x => x.Id); e.HasIndex(x => x.EmployeeId).IsUnique(); e.Property(x => x.LicenseNumber).HasMaxLength(50).IsRequired(); e.HasIndex(x => x.LicenseNumber).IsUnique(); e.Property(x => x.Specialty).HasMaxLength(200).IsRequired(); e.HasOne<Employee>().WithOne().HasForeignKey<DoctorProfile>(x => x.EmployeeId).OnDelete(DeleteBehavior.Restrict); });
        builder.Entity<RefreshSession>(e => { e.ToTable("RefreshSessions"); e.HasKey(x => x.Id); e.Property(x => x.TokenHash).HasMaxLength(64).IsRequired(); e.HasIndex(x => x.TokenHash).IsUnique(); e.HasOne<StaffUser>().WithMany().HasForeignKey(x => x.UserId).OnDelete(DeleteBehavior.Restrict); });
        builder.Entity<AuditLog>(e => { e.ToTable("AuditLogs"); e.HasKey(x => x.Id); e.Property(x => x.Action).HasMaxLength(100); e.Property(x => x.ResourceType).HasMaxLength(100); e.Property(x => x.Outcome).HasMaxLength(30); e.Property(x => x.CorrelationId).HasMaxLength(100); e.HasIndex(x => new { x.ResourceType, x.ResourceId, x.OccurredAt }); });
        builder.Entity<Permission>(e => { e.ToTable("Permissions"); e.HasKey(x => x.Id); e.Property(x => x.Code).HasMaxLength(100).IsRequired(); e.HasIndex(x => x.Code).IsUnique(); });
        builder.Entity<RolePermission>(e => { e.ToTable("RolePermissions"); e.HasKey(x => new { x.RoleId, x.PermissionId }); e.HasOne<IdentityRole<Guid>>().WithMany().HasForeignKey(x => x.RoleId).OnDelete(DeleteBehavior.Restrict); e.HasOne<Permission>().WithMany().HasForeignKey(x => x.PermissionId).OnDelete(DeleteBehavior.Restrict); });
        builder.Entity<StaffUser>().HasOne<Department>().WithMany().HasForeignKey(x => x.DepartmentId).OnDelete(DeleteBehavior.Restrict);
        builder.Entity<Patient>(e => { e.ToTable("Patients"); e.HasKey(x => x.Id); e.Property(x => x.Code).HasMaxLength(20).IsRequired(); e.HasIndex(x => x.Code).IsUnique(); e.Property(x => x.FullName).HasMaxLength(200).IsRequired(); e.Property(x => x.Phone).HasMaxLength(30); e.Property(x => x.Address).HasMaxLength(500); e.HasIndex(x => x.FullName); });
        builder.Entity<PatientContact>(e => { e.ToTable("PatientContacts"); e.HasKey(x => x.Id); e.Property(x => x.Name).HasMaxLength(200).IsRequired(); e.Property(x => x.Relationship).HasMaxLength(100).IsRequired(); e.Property(x => x.Phone).HasMaxLength(30).IsRequired(); e.HasOne<Patient>().WithMany().HasForeignKey(x => x.PatientId).OnDelete(DeleteBehavior.Restrict); });
        builder.Entity<PatientInsurance>(e => { e.ToTable("PatientInsurance"); e.HasKey(x => x.Id); e.Property(x => x.Provider).HasMaxLength(200).IsRequired(); e.Property(x => x.PolicyNumber).HasMaxLength(100).IsRequired(); e.HasIndex(x => new { x.Provider, x.PolicyNumber }).IsUnique(); e.HasOne<Patient>().WithMany().HasForeignKey(x => x.PatientId).OnDelete(DeleteBehavior.Restrict); });
        builder.Entity<Appointment>(e => { e.ToTable("Appointments"); e.HasKey(x => x.Id); e.Property(x => x.RowVersion).IsRowVersion(); e.HasIndex(x => new { x.DoctorProfileId, x.StartsAt }); e.HasIndex(x => new { x.PatientId, x.StartsAt }); e.HasOne<Patient>().WithMany().HasForeignKey(x => x.PatientId).OnDelete(DeleteBehavior.Restrict); e.HasOne<Department>().WithMany().HasForeignKey(x => x.DepartmentId).OnDelete(DeleteBehavior.Restrict); e.HasOne<DoctorProfile>().WithMany().HasForeignKey(x => x.DoctorProfileId).OnDelete(DeleteBehavior.Restrict); });
        builder.Entity<Encounter>(e => { e.ToTable("Encounters"); e.HasKey(x => x.Id); e.Property(x => x.RowVersion).IsRowVersion(); e.HasIndex(x => x.AppointmentId).IsUnique().HasFilter("[AppointmentId] IS NOT NULL"); e.HasIndex(x => new { x.DepartmentId, x.Status }); e.HasOne<Patient>().WithMany().HasForeignKey(x => x.PatientId).OnDelete(DeleteBehavior.Restrict); e.HasOne<Department>().WithMany().HasForeignKey(x => x.DepartmentId).OnDelete(DeleteBehavior.Restrict); e.HasOne<DoctorProfile>().WithMany().HasForeignKey(x => x.DoctorProfileId).OnDelete(DeleteBehavior.Restrict); e.HasOne<Appointment>().WithOne().HasForeignKey<Encounter>(x => x.AppointmentId).OnDelete(DeleteBehavior.Restrict); });
        builder.Entity<QueueTicket>(e => { e.ToTable("QueueTickets"); e.HasKey(x => x.Id); e.HasIndex(x => x.EncounterId).IsUnique(); e.HasIndex(x => new { x.DepartmentId, x.BusinessDate, x.Number }).IsUnique(); e.HasOne<Encounter>().WithOne().HasForeignKey<QueueTicket>(x => x.EncounterId).OnDelete(DeleteBehavior.Restrict); e.HasOne<Department>().WithMany().HasForeignKey(x => x.DepartmentId).OnDelete(DeleteBehavior.Restrict); });
        builder.Entity<EncounterStatusHistory>(e => { e.ToTable("EncounterStatusHistory"); e.HasKey(x => x.Id); e.HasIndex(x => new { x.EncounterId, x.OccurredAt }); e.HasOne<Encounter>().WithMany().HasForeignKey(x => x.EncounterId).OnDelete(DeleteBehavior.Restrict); e.HasOne<StaffUser>().WithMany().HasForeignKey(x => x.ActorId).OnDelete(DeleteBehavior.Restrict); });
        builder.Entity<VitalSign>(e => { e.ToTable("VitalSigns"); e.HasKey(x => x.Id); e.Property(x => x.TemperatureCelsius).HasPrecision(4, 1); e.HasIndex(x => new { x.EncounterId, x.RecordedAt }); e.HasOne<Encounter>().WithMany().HasForeignKey(x => x.EncounterId).OnDelete(DeleteBehavior.Restrict); e.HasOne<StaffUser>().WithMany().HasForeignKey(x => x.RecordedBy).OnDelete(DeleteBehavior.Restrict); });
        builder.Entity<MedicalRecord>(e => { e.ToTable("MedicalRecords"); e.HasKey(x => x.Id); e.HasIndex(x => x.EncounterId).IsUnique(); e.Property(x => x.Symptoms).HasMaxLength(4000); e.Property(x => x.History).HasMaxLength(4000); e.Property(x => x.Examination).HasMaxLength(8000); e.Property(x => x.TreatmentNotes).HasMaxLength(8000); e.HasOne<Encounter>().WithOne().HasForeignKey<MedicalRecord>(x => x.EncounterId).OnDelete(DeleteBehavior.Restrict); e.HasOne<StaffUser>().WithMany().HasForeignKey(x => x.AuthorId).OnDelete(DeleteBehavior.Restrict); });
        builder.Entity<MedicalRecordVersion>(e => { e.ToTable("MedicalRecordVersions"); e.HasKey(x => x.Id); e.HasIndex(x => new { x.MedicalRecordId, x.VersionNumber }).IsUnique(); e.Property(x => x.Reason).HasMaxLength(1000); e.Property(x => x.Symptoms).HasMaxLength(4000); e.Property(x => x.History).HasMaxLength(4000); e.Property(x => x.Examination).HasMaxLength(8000); e.Property(x => x.TreatmentNotes).HasMaxLength(8000); e.HasOne<MedicalRecord>().WithMany().HasForeignKey(x => x.MedicalRecordId).OnDelete(DeleteBehavior.Restrict); e.HasOne<StaffUser>().WithMany().HasForeignKey(x => x.AuthorId).OnDelete(DeleteBehavior.Restrict); });
        builder.Entity<Icd10Code>(e => { e.ToTable("Icd10Codes"); e.HasKey(x => x.Code); e.Property(x => x.Code).HasMaxLength(10); e.Property(x => x.Description).HasMaxLength(500); });
        builder.Entity<Diagnosis>(e => { e.ToTable("Diagnoses"); e.HasKey(x => x.Id); e.Property(x => x.Icd10Code).HasMaxLength(10); e.Property(x => x.Note).HasMaxLength(2000); e.HasIndex(x => x.EncounterId); e.HasOne<Encounter>().WithMany().HasForeignKey(x => x.EncounterId).OnDelete(DeleteBehavior.Restrict); e.HasOne<Icd10Code>().WithMany().HasForeignKey(x => x.Icd10Code).OnDelete(DeleteBehavior.Restrict); e.HasOne<StaffUser>().WithMany().HasForeignKey(x => x.RecordedBy).OnDelete(DeleteBehavior.Restrict); });
        builder.Entity<Allergy>(e => { e.ToTable("Allergies"); e.HasKey(x => x.Id); e.Property(x => x.Substance).HasMaxLength(200).IsRequired(); e.Property(x => x.Reaction).HasMaxLength(500).IsRequired(); e.Property(x => x.Severity).HasMaxLength(20).IsRequired(); e.HasIndex(x => new { x.PatientId, x.RecordedAt }); e.HasOne<Patient>().WithMany().HasForeignKey(x => x.PatientId).OnDelete(DeleteBehavior.Restrict); e.HasOne<Encounter>().WithMany().HasForeignKey(x => x.EncounterId).OnDelete(DeleteBehavior.Restrict); e.HasOne<StaffUser>().WithMany().HasForeignKey(x => x.RecordedBy).OnDelete(DeleteBehavior.Restrict); });
        builder.Entity<Medicine>(e => { e.ToTable("Medicines"); e.HasKey(x => x.Id); e.Property(x => x.Code).HasMaxLength(30).IsRequired(); e.HasIndex(x => x.Code).IsUnique(); e.Property(x => x.Name).HasMaxLength(200).IsRequired(); e.Property(x => x.Unit).HasMaxLength(50).IsRequired(); e.Property(x => x.Category).HasMaxLength(100).IsRequired(); });
        builder.Entity<MedicinePrice>(e => { e.ToTable("MedicinePrices"); e.HasKey(x => x.Id); e.Property(x => x.Amount).HasPrecision(18, 2); e.HasIndex(x => new { x.MedicineId, x.EffectiveFrom }).IsUnique(); e.ToTable(t => t.HasCheckConstraint("CK_MedicinePrices_Amount", "[Amount] > 0")); e.HasOne<Medicine>().WithMany().HasForeignKey(x => x.MedicineId).OnDelete(DeleteBehavior.Restrict); });
        builder.Entity<MedicineBatch>(e => { e.ToTable("MedicineBatches"); e.HasKey(x => x.Id); e.Property(x => x.BatchNumber).HasMaxLength(80).IsRequired(); e.Property(x => x.RowVersion).IsRowVersion(); e.HasIndex(x => new { x.MedicineId, x.BatchNumber }).IsUnique(); e.HasIndex(x => new { x.MedicineId, x.ExpiresOn }); e.ToTable(t => t.HasCheckConstraint("CK_MedicineBatches_Quantity", "[QuantityOnHand] >= 0")); e.HasOne<Medicine>().WithMany().HasForeignKey(x => x.MedicineId).OnDelete(DeleteBehavior.Restrict); });
        builder.Entity<InventoryMovement>(e => { e.ToTable("InventoryMovements"); e.HasKey(x => x.Id); e.Property(x => x.Reference).HasMaxLength(100).IsRequired(); e.HasIndex(x => new { x.BatchId, x.OccurredAt }); e.HasOne<MedicineBatch>().WithMany().HasForeignKey(x => x.BatchId).OnDelete(DeleteBehavior.Restrict); e.HasOne<StaffUser>().WithMany().HasForeignKey(x => x.ActorId).OnDelete(DeleteBehavior.Restrict); });
        builder.Entity<Prescription>(e => { e.ToTable("Prescriptions"); e.HasKey(x => x.Id); e.HasIndex(x => new { x.EncounterId, x.CreatedAt }); e.HasOne<Encounter>().WithMany().HasForeignKey(x => x.EncounterId).OnDelete(DeleteBehavior.Restrict); e.HasOne<StaffUser>().WithMany().HasForeignKey(x => x.DoctorId).OnDelete(DeleteBehavior.Restrict); });
        builder.Entity<PrescriptionCancellation>(e => { e.ToTable("PrescriptionCancellations"); e.HasKey(x => x.Id); e.Property(x => x.Reason).HasMaxLength(500).IsRequired(); e.Property(x => x.IdempotencyKey).HasMaxLength(100).IsRequired(); e.HasIndex(x => x.PrescriptionId).IsUnique(); e.HasIndex(x => x.IdempotencyKey).IsUnique(); e.HasOne<Prescription>().WithOne().HasForeignKey<PrescriptionCancellation>(x => x.PrescriptionId).OnDelete(DeleteBehavior.Restrict); e.HasOne<StaffUser>().WithMany().HasForeignKey(x => x.ActorId).OnDelete(DeleteBehavior.Restrict); });
        builder.Entity<PrescriptionAmendment>(e => { e.ToTable("PrescriptionAmendments"); e.HasKey(x => x.Id); e.Property(x => x.Reason).HasMaxLength(500).IsRequired(); e.Property(x => x.IdempotencyKey).HasMaxLength(100).IsRequired(); e.HasIndex(x => x.IdempotencyKey).IsUnique(); e.HasIndex(x => new { x.PrescriptionItemId, x.AmendedAt }); e.ToTable(t => t.HasCheckConstraint("CK_PrescriptionAmendments_Quantity", "[PreviousQuantity] > 0 AND [NewQuantity] > 0 AND [PreviousQuantity] <> [NewQuantity]")); e.HasOne<PrescriptionItem>().WithMany().HasForeignKey(x => x.PrescriptionItemId).OnDelete(DeleteBehavior.Restrict); e.HasOne<StaffUser>().WithMany().HasForeignKey(x => x.ActorId).OnDelete(DeleteBehavior.Restrict); });
        builder.Entity<PrescriptionItem>(e => { e.ToTable("PrescriptionItems"); e.HasKey(x => x.Id); e.Property(x => x.Dose).HasMaxLength(100).IsRequired(); e.Property(x => x.Route).HasMaxLength(100).IsRequired(); e.Property(x => x.Frequency).HasMaxLength(100).IsRequired(); e.HasIndex(x => x.PrescriptionId); e.ToTable(t => t.HasCheckConstraint("CK_PrescriptionItems_Quantity", "[Quantity] > 0 AND [DispensedQuantity] >= 0 AND [DispensedQuantity] <= [Quantity]")); e.HasOne<Prescription>().WithMany().HasForeignKey(x => x.PrescriptionId).OnDelete(DeleteBehavior.Restrict); e.HasOne<Medicine>().WithMany().HasForeignKey(x => x.MedicineId).OnDelete(DeleteBehavior.Restrict); });
        builder.Entity<DispensingRecord>(e => { e.ToTable("DispensingRecords"); e.HasKey(x => x.Id); e.Property(x => x.IdempotencyKey).HasMaxLength(100).IsRequired(); e.HasIndex(x => x.IdempotencyKey); e.HasOne<Prescription>().WithMany().HasForeignKey(x => x.PrescriptionId).OnDelete(DeleteBehavior.Restrict); e.HasOne<PrescriptionItem>().WithMany().HasForeignKey(x => x.PrescriptionItemId).OnDelete(DeleteBehavior.Restrict); e.HasOne<MedicineBatch>().WithMany().HasForeignKey(x => x.BatchId).OnDelete(DeleteBehavior.Restrict); e.HasOne<StaffUser>().WithMany().HasForeignKey(x => x.ActorId).OnDelete(DeleteBehavior.Restrict); });
        builder.Entity<DispenseCommand>(e => { e.ToTable("DispenseCommands"); e.HasKey(x => x.Id); e.Property(x => x.Key).HasMaxLength(100).IsRequired(); e.HasIndex(x => x.Key).IsUnique(); e.HasOne<PrescriptionItem>().WithMany().HasForeignKey(x => x.PrescriptionItemId).OnDelete(DeleteBehavior.Restrict); });
        builder.Entity<DispensingReversal>(e => { e.ToTable("DispensingReversals"); e.HasKey(x => x.Id); e.Property(x => x.Reason).HasMaxLength(500).IsRequired(); e.HasIndex(x => x.DispensingRecordId).IsUnique(); e.HasOne<DispensingRecord>().WithOne().HasForeignKey<DispensingReversal>(x => x.DispensingRecordId).OnDelete(DeleteBehavior.Restrict); e.HasOne<StaffUser>().WithMany().HasForeignKey(x => x.ActorId).OnDelete(DeleteBehavior.Restrict); });
        builder.Entity<Invoice>(e => { e.ToTable("Invoices"); e.HasKey(x => x.Id); e.HasIndex(x => x.EncounterId).IsUnique(); e.HasIndex(x => x.Status); e.Property(x => x.Total).HasPrecision(18, 2); e.Property(x => x.Paid).HasPrecision(18, 2); e.Property(x => x.Refunded).HasPrecision(18, 2); e.Property(x => x.RowVersion).IsRowVersion(); e.ToTable(t => t.HasCheckConstraint("CK_Invoices_Amounts", "[Total] >= 0 AND [Paid] >= 0 AND [Refunded] >= 0 AND [Refunded] <= [Paid]")); e.HasOne<Encounter>().WithOne().HasForeignKey<Invoice>(x => x.EncounterId).OnDelete(DeleteBehavior.Restrict); });
        builder.Entity<InvoiceItem>(e => { e.ToTable("InvoiceItems"); e.HasKey(x => x.Id); e.Property(x => x.Description).HasMaxLength(200).IsRequired(); e.Property(x => x.UnitPrice).HasPrecision(18, 2); e.Ignore(x => x.Total); e.HasIndex(x => new { x.InvoiceId, x.ServiceId }).IsUnique(); e.HasOne<Invoice>().WithMany().HasForeignKey(x => x.InvoiceId).OnDelete(DeleteBehavior.Restrict); e.HasOne<Service>().WithMany().HasForeignKey(x => x.ServiceId).OnDelete(DeleteBehavior.Restrict); });
        builder.Entity<InvoiceMedicineItem>(e => { e.ToTable("InvoiceMedicineItems"); e.HasKey(x => x.Id); e.Property(x => x.Description).HasMaxLength(200).IsRequired(); e.Property(x => x.UnitPrice).HasPrecision(18, 2); e.Ignore(x => x.Total); e.HasIndex(x => x.PrescriptionItemId).IsUnique(); e.HasIndex(x => x.InvoiceId); e.ToTable(t => t.HasCheckConstraint("CK_InvoiceMedicineItems_Amounts", "[Quantity] > 0 AND [UnitPrice] > 0")); e.HasOne<Invoice>().WithMany().HasForeignKey(x => x.InvoiceId).OnDelete(DeleteBehavior.Restrict); e.HasOne<PrescriptionItem>().WithOne().HasForeignKey<InvoiceMedicineItem>(x => x.PrescriptionItemId).OnDelete(DeleteBehavior.Restrict); e.HasOne<Medicine>().WithMany().HasForeignKey(x => x.MedicineId).OnDelete(DeleteBehavior.Restrict); });
        builder.Entity<InvoiceAdjustment>(e => { e.ToTable("InvoiceAdjustments"); e.HasKey(x => x.Id); e.Property(x => x.Amount).HasPrecision(18, 2); e.Property(x => x.Reason).HasMaxLength(500).IsRequired(); e.Property(x => x.IdempotencyKey).HasMaxLength(100).IsRequired(); e.HasIndex(x => x.IdempotencyKey).IsUnique(); e.HasIndex(x => new { x.InvoiceId, x.CreatedAt }); e.ToTable(t => t.HasCheckConstraint("CK_InvoiceAdjustments_Amount", "[Amount] > 0")); e.HasOne<Invoice>().WithMany().HasForeignKey(x => x.InvoiceId).OnDelete(DeleteBehavior.Restrict); e.HasOne<InvoiceItem>().WithMany().HasForeignKey(x => x.ServiceItemId).OnDelete(DeleteBehavior.Restrict); e.HasOne<InvoiceMedicineItem>().WithMany().HasForeignKey(x => x.MedicineItemId).OnDelete(DeleteBehavior.Restrict); e.HasOne<StaffUser>().WithMany().HasForeignKey(x => x.ActorId).OnDelete(DeleteBehavior.Restrict); });
        builder.Entity<Payment>(e => { e.ToTable("Payments"); e.HasKey(x => x.Id); e.Property(x => x.Amount).HasPrecision(18, 2); e.Property(x => x.IdempotencyKey).HasMaxLength(100).IsRequired(); e.HasIndex(x => x.IdempotencyKey).IsUnique(); e.HasIndex(x => new { x.InvoiceId, x.PaidAt }); e.HasOne<Invoice>().WithMany().HasForeignKey(x => x.InvoiceId).OnDelete(DeleteBehavior.Restrict); e.HasOne<StaffUser>().WithMany().HasForeignKey(x => x.ActorId).OnDelete(DeleteBehavior.Restrict); });
        builder.Entity<Refund>(e => { e.ToTable("Refunds"); e.HasKey(x => x.Id); e.Property(x => x.Amount).HasPrecision(18, 2); e.Property(x => x.Reason).HasMaxLength(500).IsRequired(); e.Property(x => x.IdempotencyKey).HasMaxLength(100).IsRequired(); e.HasIndex(x => x.IdempotencyKey).IsUnique(); e.HasIndex(x => x.PaymentId).IsUnique().HasFilter("[PaymentId] IS NOT NULL"); e.HasIndex(x => new { x.InvoiceId, x.RefundedAt }); e.HasOne<Invoice>().WithMany().HasForeignKey(x => x.InvoiceId).OnDelete(DeleteBehavior.Restrict); e.HasOne<Payment>().WithOne().HasForeignKey<Refund>(x => x.PaymentId).OnDelete(DeleteBehavior.Restrict); e.HasOne<StaffUser>().WithMany().HasForeignKey(x => x.ActorId).OnDelete(DeleteBehavior.Restrict); });
        builder.Entity<SupportTicket>(e => { e.ToTable("SupportTickets"); e.HasKey(x => x.Id); e.Property(x => x.Category).HasMaxLength(100).IsRequired(); e.Property(x => x.Title).HasMaxLength(200).IsRequired(); e.Property(x => x.Description).HasMaxLength(4000).IsRequired(); e.Property(x => x.Resolution).HasMaxLength(4000); e.Property(x => x.RowVersion).IsRowVersion(); e.HasIndex(x => new { x.Status, x.Priority, x.CreatedAt }); e.HasIndex(x => x.RequesterId); e.HasOne<StaffUser>().WithMany().HasForeignKey(x => x.RequesterId).OnDelete(DeleteBehavior.Restrict); e.HasOne<StaffUser>().WithMany().HasForeignKey(x => x.AssignedToId).OnDelete(DeleteBehavior.Restrict); e.HasOne<Department>().WithMany().HasForeignKey(x => x.DepartmentId).OnDelete(DeleteBehavior.Restrict); });
        builder.Entity<TicketComment>(e => { e.ToTable("TicketComments"); e.HasKey(x => x.Id); e.Property(x => x.Text).HasMaxLength(2000).IsRequired(); e.HasIndex(x => new { x.TicketId, x.CreatedAt }); e.HasOne<SupportTicket>().WithMany().HasForeignKey(x => x.TicketId).OnDelete(DeleteBehavior.Restrict); e.HasOne<StaffUser>().WithMany().HasForeignKey(x => x.AuthorId).OnDelete(DeleteBehavior.Restrict); });
        builder.Entity<LabTest>(e => { e.ToTable("LabTests"); e.HasKey(x => x.Id); e.Property(x => x.Code).HasMaxLength(30).IsRequired(); e.HasIndex(x => x.Code).IsUnique(); e.Property(x => x.Name).HasMaxLength(200).IsRequired(); e.Property(x => x.Category).HasMaxLength(100).IsRequired(); e.Property(x => x.Unit).HasMaxLength(50).IsRequired(); e.Property(x => x.ReferenceText).HasMaxLength(500); e.HasOne<Service>().WithMany().HasForeignKey(x => x.BillingServiceId).OnDelete(DeleteBehavior.Restrict); });
        builder.Entity<LabOrder>(e => { e.ToTable("LabOrders"); e.HasKey(x => x.Id); e.Property(x => x.RowVersion).IsRowVersion(); e.HasIndex(x => new { x.EncounterId, x.OrderedAt }); e.HasOne<Encounter>().WithMany().HasForeignKey(x => x.EncounterId).OnDelete(DeleteBehavior.Restrict); e.HasOne<StaffUser>().WithMany().HasForeignKey(x => x.OrderedBy).OnDelete(DeleteBehavior.Restrict); });
        builder.Entity<LabOrderItem>(e => { e.ToTable("LabOrderItems"); e.HasKey(x => x.Id); e.Property(x => x.SampleIdentifier).HasMaxLength(100); e.HasIndex(x => x.SampleIdentifier).IsUnique().HasFilter("[SampleIdentifier] IS NOT NULL"); e.Property(x => x.ResultValue).HasMaxLength(1000); e.Property(x => x.ResultUnit).HasMaxLength(50); e.Property(x => x.ReferenceText).HasMaxLength(500); e.HasIndex(x => new { x.LabOrderId, x.LabTestId }).IsUnique(); e.HasOne<LabOrder>().WithMany().HasForeignKey(x => x.LabOrderId).OnDelete(DeleteBehavior.Restrict); e.HasOne<LabTest>().WithMany().HasForeignKey(x => x.LabTestId).OnDelete(DeleteBehavior.Restrict); e.HasOne<StaffUser>().WithMany().HasForeignKey(x => x.CollectedBy).OnDelete(DeleteBehavior.Restrict); e.HasOne<StaffUser>().WithMany().HasForeignKey(x => x.EnteredBy).OnDelete(DeleteBehavior.Restrict); e.HasOne<StaffUser>().WithMany().HasForeignKey(x => x.VerifiedBy).OnDelete(DeleteBehavior.Restrict); });
        builder.Entity<LabResultAmendment>(e => { e.ToTable("LabResultAmendments"); e.HasKey(x => x.Id); e.Property(x => x.PreviousValue).HasMaxLength(1000).IsRequired(); e.Property(x => x.NewValue).HasMaxLength(1000).IsRequired(); e.Property(x => x.Reason).HasMaxLength(1000).IsRequired(); e.HasIndex(x => new { x.LabOrderItemId, x.VersionNumber }).IsUnique(); e.HasOne<LabOrderItem>().WithMany().HasForeignKey(x => x.LabOrderItemId).OnDelete(DeleteBehavior.Restrict); e.HasOne<StaffUser>().WithMany().HasForeignKey(x => x.AuthorId).OnDelete(DeleteBehavior.Restrict); });
        builder.Entity<ImagingService>(e => { e.ToTable("ImagingServices"); e.HasKey(x => x.Id); e.Property(x => x.Code).HasMaxLength(30).IsRequired(); e.HasIndex(x => x.Code).IsUnique(); e.Property(x => x.Name).HasMaxLength(200).IsRequired(); e.HasOne<Service>().WithMany().HasForeignKey(x => x.BillingServiceId).OnDelete(DeleteBehavior.Restrict); });
        builder.Entity<ImagingOrder>(e => { e.ToTable("ImagingOrders"); e.HasKey(x => x.Id); e.Property(x => x.RowVersion).IsRowVersion(); e.HasIndex(x => new { x.EncounterId, x.OrderedAt }); e.HasOne<Encounter>().WithMany().HasForeignKey(x => x.EncounterId).OnDelete(DeleteBehavior.Restrict); e.HasOne<StaffUser>().WithMany().HasForeignKey(x => x.OrderedBy).OnDelete(DeleteBehavior.Restrict); });
        builder.Entity<ImagingOrderItem>(e => { e.ToTable("ImagingOrderItems"); e.HasKey(x => x.Id); e.HasIndex(x => new { x.ImagingOrderId, x.ImagingServiceId }).IsUnique(); e.HasOne<ImagingOrder>().WithMany().HasForeignKey(x => x.ImagingOrderId).OnDelete(DeleteBehavior.Restrict); e.HasOne<ImagingService>().WithMany().HasForeignKey(x => x.ImagingServiceId).OnDelete(DeleteBehavior.Restrict); });
        builder.Entity<ImagingReport>(e => { e.ToTable("ImagingReports"); e.HasKey(x => x.Id); e.HasIndex(x => x.ImagingOrderId).IsUnique(); e.Property(x => x.Findings).HasMaxLength(8000).IsRequired(); e.Property(x => x.Conclusion).HasMaxLength(4000).IsRequired(); e.HasOne<ImagingOrder>().WithOne().HasForeignKey<ImagingReport>(x => x.ImagingOrderId).OnDelete(DeleteBehavior.Restrict); e.HasOne<StaffUser>().WithMany().HasForeignKey(x => x.AuthorId).OnDelete(DeleteBehavior.Restrict); e.HasOne<StaffUser>().WithMany().HasForeignKey(x => x.VerifiedBy).OnDelete(DeleteBehavior.Restrict); });
        builder.Entity<ImagingReportAmendment>(e => { e.ToTable("ImagingReportAmendments"); e.HasKey(x => x.Id); e.HasIndex(x => new { x.ImagingReportId, x.VersionNumber }).IsUnique(); e.Property(x => x.Findings).HasMaxLength(8000).IsRequired(); e.Property(x => x.Conclusion).HasMaxLength(4000).IsRequired(); e.Property(x => x.Reason).HasMaxLength(1000).IsRequired(); e.HasOne<ImagingReport>().WithMany().HasForeignKey(x => x.ImagingReportId).OnDelete(DeleteBehavior.Restrict); e.HasOne<StaffUser>().WithMany().HasForeignKey(x => x.AuthorId).OnDelete(DeleteBehavior.Restrict); });
        builder.Entity<ImagingAttachment>(e => { e.ToTable("ImagingAttachments"); e.HasKey(x => x.Id); e.Property(x => x.FileName).HasMaxLength(120).IsRequired(); e.Property(x => x.ContentType).HasMaxLength(100).IsRequired(); e.Property(x => x.Content).HasColumnType("varbinary(max)").IsRequired(); e.HasIndex(x => x.ImagingOrderId); e.HasOne<ImagingOrder>().WithMany().HasForeignKey(x => x.ImagingOrderId).OnDelete(DeleteBehavior.Restrict); e.HasOne<StaffUser>().WithMany().HasForeignKey(x => x.UploadedBy).OnDelete(DeleteBehavior.Restrict); });
        builder.Entity<UserNotification>(e => { e.ToTable("UserNotifications"); e.HasKey(x => x.Id); e.Property(x => x.Kind).HasMaxLength(60).IsRequired(); e.Property(x => x.ResourceType).HasMaxLength(100).IsRequired(); e.HasIndex(x => new { x.UserId, x.CreatedAt }); e.HasIndex(x => new { x.UserId, x.ReadAt }); e.HasIndex(x => new { x.DispatchedAt, x.CreatedAt }); e.HasOne<StaffUser>().WithMany().HasForeignKey(x => x.UserId).OnDelete(DeleteBehavior.Restrict); });
    }
}
