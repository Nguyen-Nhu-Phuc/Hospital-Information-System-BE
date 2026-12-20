using ClosedXML.Excel;
using MediCore.Infrastructure;
using Microsoft.EntityFrameworkCore;

namespace MediCore.Api;

public static class ReportEndpoints
{
    public static void MapReportEndpoints(this RouteGroupBuilder api)
    {
        var reports = api.MapGroup("/reports").RequireAuthorization("reports.read");
        reports.MapGet("/overview", async (Guid? departmentId, MediCoreDbContext db, CancellationToken ct) =>
        {
            var encounters = db.Encounters.AsNoTracking().Where(x => departmentId == null || x.DepartmentId == departmentId);
            var invoices = from invoice in db.Invoices.AsNoTracking() join encounter in db.Encounters.AsNoTracking() on invoice.EncounterId equals encounter.Id where departmentId == null || encounter.DepartmentId == departmentId select invoice;
            return Results.Ok(new
            {
                Patients = await db.Patients.AsNoTracking().CountAsync(x => !x.IsArchived, ct),
                Appointments = await db.Appointments.AsNoTracking().CountAsync(x => departmentId == null || x.DepartmentId == departmentId, ct),
                Encounters = await encounters.CountAsync(ct),
                Billed = await invoices.SumAsync(x => (decimal?)x.Total, ct) ?? 0m,
                Collected = await invoices.SumAsync(x => (decimal?)(x.Paid - x.Refunded), ct) ?? 0m,
                Outstanding = await invoices.SumAsync(x => (decimal?)(x.Total - x.Paid + x.Refunded), ct) ?? 0m
            });
        });
        reports.MapGet("/visits", async (DateOnly from, DateOnly to, Guid? departmentId, MediCoreDbContext db, CancellationToken ct) =>
        {
            var (start, end) = Range(from, to);
            var appointments = await db.Appointments.AsNoTracking().CountAsync(x => x.StartsAt >= start && x.StartsAt < end && (departmentId == null || x.DepartmentId == departmentId), ct);
            var byStatus = await db.Encounters.AsNoTracking().Where(x => x.CreatedAt >= start && x.CreatedAt < end && (departmentId == null || x.DepartmentId == departmentId)).GroupBy(x => x.Status).Select(x => new { Status = x.Key, Count = x.Count() }).ToListAsync(ct);
            return Results.Ok(new { From = from, To = to, Appointments = appointments, Encounters = byStatus });
        });
        reports.MapGet("/revenue", async (DateOnly from, DateOnly to, Guid? departmentId, MediCoreDbContext db, CancellationToken ct) =>
        {
            var (start, end) = Range(from, to);
            var invoiceIds = from invoice in db.Invoices join encounter in db.Encounters on invoice.EncounterId equals encounter.Id where departmentId == null || encounter.DepartmentId == departmentId select invoice.Id;
            var billed = await db.Invoices.AsNoTracking().Where(x => x.CreatedAt >= start && x.CreatedAt < end && invoiceIds.Contains(x.Id)).SumAsync(x => (decimal?)x.Total, ct) ?? 0m;
            var collected = await db.Payments.AsNoTracking().Where(x => x.PaidAt >= start && x.PaidAt < end && invoiceIds.Contains(x.InvoiceId)).SumAsync(x => (decimal?)x.Amount, ct) ?? 0m;
            var refunded = await db.Refunds.AsNoTracking().Where(x => x.RefundedAt >= start && x.RefundedAt < end && invoiceIds.Contains(x.InvoiceId)).SumAsync(x => (decimal?)x.Amount, ct) ?? 0m;
            return Results.Ok(new { From = from, To = to, Billed = billed, Collected = collected, Refunded = refunded, NetCollected = collected - refunded });
        });
        reports.MapGet("/inventory", async (MediCoreDbContext db, CancellationToken ct) =>
        {
            var today = DateOnly.FromDateTime(DateTime.UtcNow);
            var alertDate = today.AddDays(30);
            var rows = await db.Medicines.AsNoTracking().OrderBy(x => x.Code).Take(1000).Select(x => new
            {
                x.Id, x.Code, x.Name, x.ReorderLevel,
                UsableStock = db.MedicineBatches.Where(b => b.MedicineId == x.Id && b.ExpiresOn > today).Sum(b => (int?)b.QuantityOnHand) ?? 0,
                ExpiringUnits = db.MedicineBatches.Where(b => b.MedicineId == x.Id && b.ExpiresOn > today && b.ExpiresOn <= alertDate).Sum(b => (int?)b.QuantityOnHand) ?? 0
            }).ToListAsync(ct);
            return Results.Ok(rows.Select(x => new { x.Id, x.Code, x.Name, x.UsableStock, x.ExpiringUnits, LowStock = x.UsableStock <= x.ReorderLevel }));
        });
        reports.MapGet("/export", async (DateOnly from, DateOnly to, Guid? departmentId, MediCoreDbContext db, CancellationToken ct) =>
        {
            var (start, end) = Range(from, to);
            var rows = await (from invoice in db.Invoices.AsNoTracking() join encounter in db.Encounters.AsNoTracking() on invoice.EncounterId equals encounter.Id where invoice.CreatedAt >= start && invoice.CreatedAt < end && (departmentId == null || encounter.DepartmentId == departmentId) orderby invoice.CreatedAt select new { invoice.Id, invoice.CreatedAt, encounter.DepartmentId, invoice.Total, invoice.Paid, invoice.Refunded }).Take(10000).ToListAsync(ct);
            using var workbook = new XLWorkbook();
            var sheet = workbook.Worksheets.Add("Revenue");
            foreach (var (column, heading) in new[] { "Invoice ID", "UTC Created", "Department ID", "Billed VND", "Paid VND", "Refunded VND" }.Select((x, i) => (i + 1, x))) sheet.Cell(1, column).Value = heading;
            for (var i = 0; i < rows.Count; i++)
            {
                var row = rows[i]; var n = i + 2;
                sheet.Cell(n, 1).Value = row.Id.ToString();
                sheet.Cell(n, 2).Value = row.CreatedAt.UtcDateTime;
                sheet.Cell(n, 3).Value = row.DepartmentId.ToString();
                sheet.Cell(n, 4).Value = row.Total;
                sheet.Cell(n, 5).Value = row.Paid;
                sheet.Cell(n, 6).Value = row.Refunded;
            }
            using var stream = new MemoryStream(); workbook.SaveAs(stream);
            return Results.File(stream.ToArray(), "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet", "medicore-revenue.xlsx");
        }).RequireAuthorization("reports.export");
    }

    private static (DateTimeOffset Start, DateTimeOffset End) Range(DateOnly from, DateOnly to)
    {
        if (to < from || to.DayNumber - from.DayNumber > 366) throw new ArgumentException("Report range must be at most 366 days.");
        return (new DateTimeOffset(from.ToDateTime(TimeOnly.MinValue), TimeSpan.Zero), new DateTimeOffset(to.AddDays(1).ToDateTime(TimeOnly.MinValue), TimeSpan.Zero));
    }
}
