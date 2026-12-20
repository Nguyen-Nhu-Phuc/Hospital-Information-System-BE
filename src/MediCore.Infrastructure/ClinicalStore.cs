using System.Data;
using MediCore.Application;
using MediCore.Application.Clinical;
using MediCore.Domain.Clinical;
using MediCore.Domain.Visits;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;

namespace MediCore.Infrastructure;

public sealed class ClinicalStore(MediCoreDbContext db) : IClinicalStore
{
    public Task<Encounter?> EncounterAsync(Guid id, CancellationToken ct) => db.Encounters.SingleOrDefaultAsync(x => x.Id == id, ct);
    public Task<MedicalRecord?> RecordAsync(Guid id, CancellationToken ct) => db.MedicalRecords.SingleOrDefaultAsync(x => x.Id == id, ct);
    public Task<bool> RecordExistsForEncounterAsync(Guid encounterId, CancellationToken ct) => db.MedicalRecords.AnyAsync(x => x.EncounterId == encounterId, ct);
    public Task<bool> DoctorAssignedAsync(Guid encounterId, Guid actorId, CancellationToken ct) =>
        db.Encounters.AnyAsync(x => x.Id == encounterId && x.DoctorProfileId != null && db.DoctorProfiles.Any(d => d.Id == x.DoctorProfileId && db.Employees.Any(e => e.Id == d.EmployeeId && e.UserId == actorId && e.IsActive)), ct);
    public Task<bool> NurseInDepartmentAsync(Guid departmentId, Guid actorId, CancellationToken ct) =>
        db.Employees.AnyAsync(e => e.DepartmentId == departmentId && e.UserId == actorId && e.IsActive && db.UserRoles.Any(ur => ur.UserId == actorId && db.Roles.Any(r => r.Id == ur.RoleId && r.Name == "Nurse")), ct);
    public Task<bool> IcdExistsAsync(string code, CancellationToken ct) => db.Icd10Codes.AnyAsync(x => x.Code == code, ct);
    public async Task<int> LatestVersionAsync(Guid recordId, CancellationToken ct) => await db.MedicalRecordVersions.Where(x => x.MedicalRecordId == recordId).MaxAsync(x => (int?)x.VersionNumber, ct) ?? 1;
    public async Task<T> InSerializableTransactionAsync<T>(Func<Task<T>> action, CancellationToken ct)
    {
        try
        {
            await using var transaction = await db.Database.BeginTransactionAsync(IsolationLevel.Serializable, ct);
            var result = await action();
            await transaction.CommitAsync(ct);
            return result;
        }
        catch (SqlException ex) when (ex.Number is 1205 or 3960)
        {
            throw new ConflictException("Concurrent amendment conflict. Please retry.");
        }
    }
    public void Add<T>(T entity) where T : class => db.Add(entity);
    public Task SaveAsync(CancellationToken ct) => db.SaveChangesAsync(ct);
}
