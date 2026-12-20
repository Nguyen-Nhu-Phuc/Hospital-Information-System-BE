using System.Data;
using MediCore.Application;
using MediCore.Application.Laboratory;
using MediCore.Domain.Laboratory;
using MediCore.Domain.Visits;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;

namespace MediCore.Infrastructure;

public sealed class LabStore(MediCoreDbContext db) : ILabStore
{
    public Task<Encounter?> EncounterAsync(Guid id, CancellationToken ct) => db.Encounters.SingleOrDefaultAsync(x => x.Id == id, ct);
    public Task<bool> DoctorAssignedAsync(Guid encounterId, Guid actorId, CancellationToken ct) => db.Encounters.AnyAsync(x => x.Id == encounterId && x.DoctorProfileId != null && db.DoctorProfiles.Any(d => d.Id == x.DoctorProfileId && db.Employees.Any(e => e.Id == d.EmployeeId && e.UserId == actorId && e.IsActive)), ct);
    public Task<bool> LabStaffForOrderAsync(Guid orderId, Guid actorId, CancellationToken ct) =>
        (from order in db.LabOrders join encounter in db.Encounters on order.EncounterId equals encounter.Id join user in db.Users on encounter.DepartmentId equals user.DepartmentId where order.Id == orderId && user.Id == actorId && user.IsActive && db.UserRoles.Any(ur => ur.UserId == actorId && db.Roles.Any(r => r.Id == ur.RoleId && r.Name == "LabTechnician")) select order.Id).AnyAsync(ct);
    public Task<LabTest?> TestAsync(Guid id, CancellationToken ct) => db.LabTests.SingleOrDefaultAsync(x => x.Id == id, ct);
    public Task<bool> BillingServiceActiveAsync(Guid id, CancellationToken ct) => db.Services.AnyAsync(x => x.Id == id && x.IsActive, ct);
    public Task<LabOrder?> OrderAsync(Guid id, CancellationToken ct) => db.LabOrders.SingleOrDefaultAsync(x => x.Id == id, ct);
    public Task<LabOrderItem?> ItemAsync(Guid id, CancellationToken ct) => db.LabOrderItems.SingleOrDefaultAsync(x => x.Id == id, ct);
    public async Task<IReadOnlyList<LabOrderItem>> ItemsAsync(Guid orderId, CancellationToken ct) => await db.LabOrderItems.Where(x => x.LabOrderId == orderId).ToListAsync(ct);
    public async Task<int> LatestAmendmentVersionAsync(Guid itemId, CancellationToken ct) => await db.LabResultAmendments.Where(x => x.LabOrderItemId == itemId).MaxAsync(x => (int?)x.VersionNumber, ct) ?? 1;
    public async Task<T> InSerializableTransactionAsync<T>(Func<Task<T>> action, CancellationToken ct)
    {
        try
        {
            await using var transaction = await db.Database.BeginTransactionAsync(IsolationLevel.Serializable, ct);
            var result = await action(); await transaction.CommitAsync(ct); return result;
        }
        catch (SqlException ex) when (ex.Number is 1205 or 3960 or 2601 or 2627)
        {
            throw new ConflictException("Concurrent laboratory request conflict. Please retry.");
        }
    }
    public void Add<T>(T entity) where T : class => db.Add(entity);
    public Task SaveAsync(CancellationToken ct) => db.SaveChangesAsync(ct);
}
