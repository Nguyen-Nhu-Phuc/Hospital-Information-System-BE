using MediCore.Contracts;
using MediCore.Domain.Clinical;
using MediCore.Domain.Visits;

namespace MediCore.Application.Clinical;

public interface IClinicalStore
{
    Task<Encounter?> EncounterAsync(Guid id, CancellationToken ct);
    Task<MedicalRecord?> RecordAsync(Guid id, CancellationToken ct);
    Task<bool> RecordExistsForEncounterAsync(Guid encounterId, CancellationToken ct);
    Task<bool> DoctorAssignedAsync(Guid encounterId, Guid actorId, CancellationToken ct);
    Task<bool> NurseInDepartmentAsync(Guid departmentId, Guid actorId, CancellationToken ct);
    Task<bool> IcdExistsAsync(string code, CancellationToken ct);
    Task<int> LatestVersionAsync(Guid recordId, CancellationToken ct);
    Task<T> InSerializableTransactionAsync<T>(Func<Task<T>> action, CancellationToken ct);
    void Add<T>(T entity) where T : class;
    Task SaveAsync(CancellationToken ct);
}

public sealed class ClinicalService(IClinicalStore store)
{
    public async Task<Guid> RecordAllergyAsync(Guid encounterId, Guid actorId, AllergyRequest request, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(request);
        var encounter = await store.EncounterAsync(encounterId, ct) ?? throw new NotFoundException("Encounter not found.");
        if (encounter.Status is not (EncounterStatus.Waiting or EncounterStatus.InProgress)) throw new ConflictException("Encounter does not accept allergy observations.");
        if (!await store.NurseInDepartmentAsync(encounter.DepartmentId, actorId, ct) && !await store.DoctorAssignedAsync(encounterId, actorId, ct)) throw new ForbiddenException("Clinical assignment required.");
        var allergy = new Allergy(encounter.PatientId, encounterId, actorId, request.Substance, request.Reaction, request.Severity);
        store.Add(allergy);
        await store.SaveAsync(ct);
        return allergy.Id;
    }
    public async Task<Guid> RecordVitalsAsync(Guid encounterId, Guid actorId, VitalSignRequest request, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(request);
        var encounter = await store.EncounterAsync(encounterId, ct) ?? throw new NotFoundException("Encounter not found.");
        if (encounter.Status is not (EncounterStatus.Waiting or EncounterStatus.InProgress)) throw new ConflictException("Encounter does not accept observations.");
        if (!await store.NurseInDepartmentAsync(encounter.DepartmentId, actorId, ct) && !await store.DoctorAssignedAsync(encounterId, actorId, ct)) throw new ForbiddenException("Clinical assignment required.");
        var vital = new VitalSign(encounterId, actorId, request.SystolicMmHg, request.DiastolicMmHg, request.HeartRatePerMinute, request.TemperatureCelsius, request.OxygenSaturationPercent);
        store.Add(vital); await store.SaveAsync(ct);
        return vital.Id;
    }

    public async Task<Guid> CreateRecordAsync(Guid encounterId, Guid actorId, ClinicalRecordRequest request, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(request);
        var encounter = await store.EncounterAsync(encounterId, ct) ?? throw new NotFoundException("Encounter not found.");
        if (encounter.Status != EncounterStatus.InProgress) throw new ConflictException("Encounter must be in progress.");
        if (!await store.DoctorAssignedAsync(encounterId, actorId, ct)) throw new ForbiddenException("Assigned doctor required.");
        if (await store.RecordExistsForEncounterAsync(encounterId, ct)) throw new ConflictException("Medical record already exists.");
        var record = new MedicalRecord(encounterId, actorId, request.Symptoms, request.History, request.Examination, request.TreatmentNotes);
        store.Add(record); await store.SaveAsync(ct);
        return record.Id;
    }

    public async Task UpdateRecordAsync(Guid recordId, Guid actorId, ClinicalRecordRequest request, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(request);
        var record = await store.RecordAsync(recordId, ct) ?? throw new NotFoundException("Medical record not found.");
        if (!await store.DoctorAssignedAsync(record.EncounterId, actorId, ct)) throw new ForbiddenException("Assigned doctor required.");
        record.Update(actorId, request.Symptoms, request.History, request.Examination, request.TreatmentNotes);
        await store.SaveAsync(ct);
    }

    public async Task SignAsync(Guid recordId, Guid actorId, CancellationToken ct)
    {
        var record = await store.RecordAsync(recordId, ct) ?? throw new NotFoundException("Medical record not found.");
        if (!await store.DoctorAssignedAsync(record.EncounterId, actorId, ct)) throw new ForbiddenException("Assigned doctor required.");
        record.Sign(actorId); await store.SaveAsync(ct);
    }

    public Task<int> AmendAsync(Guid recordId, Guid actorId, AmendmentRequest request, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(request);
        return store.InSerializableTransactionAsync(async () =>
        {
            var record = await store.RecordAsync(recordId, ct) ?? throw new NotFoundException("Medical record not found.");
            if (record.SignedAt is null) throw new ConflictException("Record must be signed before amendment.");
            if (!await store.DoctorAssignedAsync(record.EncounterId, actorId, ct)) throw new ForbiddenException("Assigned doctor required.");
            var version = Math.Max(1, await store.LatestVersionAsync(recordId, ct)) + 1;
            store.Add(new MedicalRecordVersion(recordId, version, actorId, request.Reason, request.Symptoms, request.History, request.Examination, request.TreatmentNotes));
            await store.SaveAsync(ct);
            return version;
        }, ct);
    }

    public async Task<Guid> AddDiagnosisAsync(Guid encounterId, Guid actorId, DiagnosisRequest request, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(request);
        var encounter = await store.EncounterAsync(encounterId, ct) ?? throw new NotFoundException("Encounter not found.");
        if (encounter.Status != EncounterStatus.InProgress) throw new ConflictException("Encounter must be in progress.");
        if (!await store.DoctorAssignedAsync(encounterId, actorId, ct)) throw new ForbiddenException("Assigned doctor required.");
        if (string.IsNullOrWhiteSpace(request.Icd10Code)) throw new ArgumentException("ICD-10 code is required.");
        if (!await store.IcdExistsAsync(request.Icd10Code.Trim().ToUpperInvariant(), ct)) throw new ArgumentException("Unknown ICD-10 code.");
        var diagnosis = new Diagnosis(encounterId, request.Icd10Code, request.Note, actorId);
        store.Add(diagnosis); await store.SaveAsync(ct);
        return diagnosis.Id;
    }
}
