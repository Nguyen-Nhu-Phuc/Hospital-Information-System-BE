using System.Data;
using MediCore.Application;
using MediCore.Application.Visits;
using MediCore.Domain.Visits;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;

namespace MediCore.Infrastructure;

public sealed class VisitStore(MediCoreDbContext db) : IVisitStore
{
    public Task<Patient?> PatientAsync(Guid id, CancellationToken ct) => db.Patients.SingleOrDefaultAsync(x => x.Id == id, ct);
    public Task<Appointment?> AppointmentAsync(Guid id, CancellationToken ct) => db.Appointments.SingleOrDefaultAsync(x => x.Id == id, ct);
    public Task<Encounter?> EncounterAsync(Guid id, CancellationToken ct) => db.Encounters.SingleOrDefaultAsync(x => x.Id == id, ct);
    public Task<PatientContact?> ContactAsync(Guid id, CancellationToken ct) => db.PatientContacts.SingleOrDefaultAsync(x => x.Id == id, ct);
    public Task<PatientInsurance?> InsuranceAsync(Guid id, CancellationToken ct) => db.PatientInsurance.SingleOrDefaultAsync(x => x.Id == id, ct);
    public Task<bool> DepartmentActiveAsync(Guid id, CancellationToken ct) => db.Departments.AnyAsync(x => x.Id == id && x.IsActive, ct);
    public Task<bool> DoctorInDepartmentAsync(Guid doctorId, Guid departmentId, CancellationToken ct) =>
        db.DoctorProfiles.AnyAsync(x => x.Id == doctorId && db.Employees.Any(e => e.Id == x.EmployeeId && e.DepartmentId == departmentId && e.IsActive), ct);
    public Task<bool> DoctorConflictAsync(Guid doctorId, DateTimeOffset startsAt, DateTimeOffset endsAt, Guid? excludeId, CancellationToken ct) =>
        db.Appointments.AnyAsync(x => x.DoctorProfileId == doctorId && x.Id != excludeId && (x.Status == AppointmentStatus.Scheduled || x.Status == AppointmentStatus.CheckedIn) && x.StartsAt < endsAt && x.EndsAt > startsAt, ct);
    public Task<bool> InsuranceExistsAsync(string provider, string policyNumber, Guid? excludeId, CancellationToken ct) =>
        db.PatientInsurance.AnyAsync(x => x.Provider == provider && x.PolicyNumber == policyNumber && x.Id != excludeId, ct);
    public Task<bool> HasSignedRecordAsync(Guid encounterId, CancellationToken ct) =>
        db.MedicalRecords.AnyAsync(x => x.EncounterId == encounterId && x.SignedAt != null, ct);

    public async Task<int> NextQueueNumberAsync(Guid departmentId, DateOnly businessDate, CancellationToken ct)
    {
        var resource = $"queue:{departmentId:N}:{businessDate:yyyyMMdd}";
        var result = new SqlParameter("@result", SqlDbType.Int) { Direction = ParameterDirection.Output };
        var key = new SqlParameter("@resource", resource);
        await db.Database.ExecuteSqlRawAsync("EXEC @result = sp_getapplock @Resource = @resource, @LockMode = 'Exclusive', @LockOwner = 'Transaction'", [result, key], ct);
        if (result.Value is not int value || value < 0) throw new ConflictException("Queue is temporarily unavailable.");
        return (await db.QueueTickets.Where(x => x.DepartmentId == departmentId && x.BusinessDate == businessDate).MaxAsync(x => (int?)x.Number, ct) ?? 0) + 1;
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
        catch (SqlException ex) when (ex.Number is 1205 or 3960)
        {
            throw new ConflictException("Concurrent request conflict. Please retry.");
        }
    }

    public void Add<T>(T entity) where T : class => db.Add(entity);
    public Task SaveAsync(CancellationToken ct) => db.SaveChangesAsync(ct);
}
