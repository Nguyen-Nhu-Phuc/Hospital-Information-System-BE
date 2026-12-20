using MediCore.Contracts;
using MediCore.Domain.Visits;

namespace MediCore.Application.Visits;

public interface IVisitStore
{
    Task<Patient?> PatientAsync(Guid id, CancellationToken ct);
    Task<Appointment?> AppointmentAsync(Guid id, CancellationToken ct);
    Task<Encounter?> EncounterAsync(Guid id, CancellationToken ct);
    Task<PatientContact?> ContactAsync(Guid id, CancellationToken ct);
    Task<PatientInsurance?> InsuranceAsync(Guid id, CancellationToken ct);
    Task<bool> DepartmentActiveAsync(Guid id, CancellationToken ct);
    Task<bool> DoctorInDepartmentAsync(Guid doctorId, Guid departmentId, CancellationToken ct);
    Task<bool> DoctorConflictAsync(Guid doctorId, DateTimeOffset startsAt, DateTimeOffset endsAt, Guid? excludeId, CancellationToken ct);
    Task<bool> InsuranceExistsAsync(string provider, string policyNumber, Guid? excludeId, CancellationToken ct);
    Task<bool> HasSignedRecordAsync(Guid encounterId, CancellationToken ct);
    Task<int> NextQueueNumberAsync(Guid departmentId, DateOnly businessDate, CancellationToken ct);
    Task<T> InSerializableTransactionAsync<T>(Func<Task<T>> action, CancellationToken ct);
    void Add<T>(T entity) where T : class;
    Task SaveAsync(CancellationToken ct);
}

public sealed class VisitService(IVisitStore store)
{
    public async Task<PatientResponse> CreatePatientAsync(PatientCreateRequest request, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(request);
        var patient = new Patient(request.FullName, request.DateOfBirth, request.Sex, request.Phone, request.Address);
        if (request.Insurance is { } insurance && await store.InsuranceExistsAsync(insurance.Provider, insurance.PolicyNumber, null, ct)) throw new ConflictException("Insurance policy already belongs to a patient.");
        store.Add(patient);
        if (request.EmergencyContact is { } contact) store.Add(new PatientContact(patient.Id, contact.Name, contact.Relationship, contact.Phone));
        if (request.Insurance is { } policy) store.Add(new PatientInsurance(patient.Id, policy.Provider, policy.PolicyNumber, policy.ExpiresOn));
        await store.SaveAsync(ct);
        return Map(patient);
    }

    public async Task<PatientResponse> UpdatePatientAsync(Guid id, PatientUpdateRequest request, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(request);
        var patient = await store.PatientAsync(id, ct) ?? throw new NotFoundException("Patient not found.");
        patient.Update(request.FullName, request.DateOfBirth, request.Sex, request.Phone, request.Address);
        await store.SaveAsync(ct);
        return Map(patient);
    }

    public async Task ArchivePatientAsync(Guid id, CancellationToken ct)
    {
        var patient = await store.PatientAsync(id, ct) ?? throw new NotFoundException("Patient not found.");
        patient.Archive();
        await store.SaveAsync(ct);
    }

    public async Task<Guid> AddContactAsync(Guid patientId, ContactInput request, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(request);
        var patient = await store.PatientAsync(patientId, ct) ?? throw new NotFoundException("Patient not found.");
        if (patient.IsArchived) throw new ConflictException("Patient is archived.");
        var contact = new PatientContact(patientId, request.Name, request.Relationship, request.Phone);
        store.Add(contact);
        await store.SaveAsync(ct);
        return contact.Id;
    }

    public async Task<Guid> AddInsuranceAsync(Guid patientId, InsuranceInput request, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(request);
        var patient = await store.PatientAsync(patientId, ct) ?? throw new NotFoundException("Patient not found.");
        if (patient.IsArchived) throw new ConflictException("Patient is archived.");
        if (await store.InsuranceExistsAsync(request.Provider, request.PolicyNumber, null, ct)) throw new ConflictException("Insurance policy already belongs to a patient.");
        var insurance = new PatientInsurance(patientId, request.Provider, request.PolicyNumber, request.ExpiresOn);
        store.Add(insurance);
        await store.SaveAsync(ct);
        return insurance.Id;
    }

    public async Task UpdateContactAsync(Guid patientId, Guid contactId, ContactInput request, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(request);
        var contact = await store.ContactAsync(contactId, ct);
        if (contact is null || contact.PatientId != patientId) throw new NotFoundException("Emergency contact not found.");
        var patient = await store.PatientAsync(patientId, ct) ?? throw new NotFoundException("Patient not found.");
        if (patient.IsArchived) throw new ConflictException("Patient is archived.");
        contact.Update(request.Name, request.Relationship, request.Phone);
        await store.SaveAsync(ct);
    }

    public async Task UpdateInsuranceAsync(Guid patientId, Guid insuranceId, InsuranceInput request, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(request);
        var insurance = await store.InsuranceAsync(insuranceId, ct);
        if (insurance is null || insurance.PatientId != patientId) throw new NotFoundException("Insurance not found.");
        var patient = await store.PatientAsync(patientId, ct) ?? throw new NotFoundException("Patient not found.");
        if (patient.IsArchived) throw new ConflictException("Patient is archived.");
        if (await store.InsuranceExistsAsync(request.Provider, request.PolicyNumber, insuranceId, ct)) throw new ConflictException("Insurance policy already belongs to a patient.");
        insurance.Update(request.Provider, request.PolicyNumber, request.ExpiresOn);
        await store.SaveAsync(ct);
    }

    public async Task<AppointmentResponse> ScheduleAsync(AppointmentCreateRequest request, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(request);
        return await store.InSerializableTransactionAsync(async () =>
        {
            var patient = await store.PatientAsync(request.PatientId, ct);
            if (patient is null || patient.IsArchived) throw new NotFoundException("Active patient not found.");
            if (!await store.DepartmentActiveAsync(request.DepartmentId, ct) || !await store.DoctorInDepartmentAsync(request.DoctorProfileId, request.DepartmentId, ct)) throw new ArgumentException("Active department and assigned doctor are required.");
            var appointment = new Appointment(request.PatientId, request.DepartmentId, request.DoctorProfileId, request.StartsAt, request.EndsAt);
            if (await store.DoctorConflictAsync(request.DoctorProfileId, appointment.StartsAt, appointment.EndsAt, null, ct)) throw new ConflictException("Doctor already has an overlapping appointment.");
            store.Add(appointment);
            await store.SaveAsync(ct);
            return Map(appointment);
        }, ct);
    }

    public async Task<EncounterResponse> CheckInAsync(Guid appointmentId, Guid actorId, CancellationToken ct)
    {
        if (actorId == Guid.Empty) throw new ArgumentException("Actor is required.");
        return await store.InSerializableTransactionAsync(async () =>
        {
            var appointment = await store.AppointmentAsync(appointmentId, ct) ?? throw new NotFoundException("Appointment not found.");
            appointment.CheckIn();
            var encounter = new Encounter(appointment.PatientId, appointment.DepartmentId, appointment.DoctorProfileId, appointment.Id);
            var from = encounter.Status;
            encounter.MoveTo(EncounterStatus.Waiting);
            var businessDate = DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(DateTimeOffset.UtcNow, TimeZoneInfo.FindSystemTimeZoneById("Asia/Ho_Chi_Minh")).DateTime);
            var number = await store.NextQueueNumberAsync(appointment.DepartmentId, businessDate, ct);
            store.Add(encounter);
            store.Add(new QueueTicket(encounter.Id, appointment.DepartmentId, businessDate, number));
            store.Add(new EncounterStatusHistory(encounter.Id, from, encounter.Status, actorId));
            await store.SaveAsync(ct);
            return new EncounterResponse(encounter.Id, encounter.PatientId, encounter.DepartmentId, encounter.DoctorProfileId, encounter.AppointmentId, encounter.Status, number);
        }, ct);
    }

    public Task<AppointmentResponse> RescheduleAsync(Guid id, AppointmentRescheduleRequest request, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(request);
        return store.InSerializableTransactionAsync(async () =>
        {
            var appointment = await store.AppointmentAsync(id, ct) ?? throw new NotFoundException("Appointment not found.");
            appointment.Reschedule(request.StartsAt, request.EndsAt);
            if (await store.DoctorConflictAsync(appointment.DoctorProfileId, appointment.StartsAt, appointment.EndsAt, id, ct)) throw new ConflictException("Doctor already has an overlapping appointment.");
            await store.SaveAsync(ct);
            return Map(appointment);
        }, ct);
    }

    public async Task<EncounterResponse> WalkInAsync(Guid patientId, Guid departmentId, Guid? doctorProfileId, Guid actorId, CancellationToken ct)
    {
        if (actorId == Guid.Empty) throw new ArgumentException("Actor is required.");
        return await store.InSerializableTransactionAsync(async () =>
        {
            var patient = await store.PatientAsync(patientId, ct);
            if (patient is null || patient.IsArchived) throw new NotFoundException("Active patient not found.");
            if (!await store.DepartmentActiveAsync(departmentId, ct) || (doctorProfileId is Guid doctor && !await store.DoctorInDepartmentAsync(doctor, departmentId, ct))) throw new ArgumentException("Active department and assigned doctor are required.");
            var encounter = new Encounter(patientId, departmentId, doctorProfileId, null);
            var from = encounter.Status;
            encounter.MoveTo(EncounterStatus.Waiting);
            var businessDate = DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(DateTimeOffset.UtcNow, TimeZoneInfo.FindSystemTimeZoneById("Asia/Ho_Chi_Minh")).DateTime);
            var number = await store.NextQueueNumberAsync(departmentId, businessDate, ct);
            store.Add(encounter);
            store.Add(new QueueTicket(encounter.Id, departmentId, businessDate, number));
            store.Add(new EncounterStatusHistory(encounter.Id, from, encounter.Status, actorId));
            await store.SaveAsync(ct);
            return new EncounterResponse(encounter.Id, encounter.PatientId, encounter.DepartmentId, encounter.DoctorProfileId, null, encounter.Status, number);
        }, ct);
    }

    public async Task<AppointmentResponse> CancelAppointmentAsync(Guid id, bool noShow, CancellationToken ct)
    {
        var appointment = await store.AppointmentAsync(id, ct) ?? throw new NotFoundException("Appointment not found.");
        if (noShow) appointment.MarkNoShow(); else appointment.Cancel();
        await store.SaveAsync(ct);
        return Map(appointment);
    }

    public async Task<EncounterResponse> MoveEncounterAsync(Guid id, EncounterStatus target, Guid actorId, CancellationToken ct)
    {
        if (actorId == Guid.Empty) throw new ArgumentException("Actor is required.");
        var encounter = await store.EncounterAsync(id, ct) ?? throw new NotFoundException("Encounter not found.");
        if (target == EncounterStatus.ReadyForDischarge && !await store.HasSignedRecordAsync(id, ct)) throw new ConflictException("A signed medical record is required before discharge.");
        var previous = encounter.Status;
        encounter.MoveTo(target);
        if (target == EncounterStatus.Completed && encounter.AppointmentId is Guid appointmentId)
        {
            var appointment = await store.AppointmentAsync(appointmentId, ct) ?? throw new NotFoundException("Linked appointment not found.");
            appointment.Complete();
        }
        store.Add(new EncounterStatusHistory(encounter.Id, previous, target, actorId));
        await store.SaveAsync(ct);
        return new EncounterResponse(encounter.Id, encounter.PatientId, encounter.DepartmentId, encounter.DoctorProfileId, encounter.AppointmentId, encounter.Status, null);
    }

    private static PatientResponse Map(Patient x) => new(x.Id, x.Code, x.FullName, x.DateOfBirth, x.Sex, x.Phone, x.Address, x.IsArchived);
    private static AppointmentResponse Map(Appointment x) => new(x.Id, x.PatientId, x.DepartmentId, x.DoctorProfileId, x.StartsAt, x.EndsAt, x.Status);
}
