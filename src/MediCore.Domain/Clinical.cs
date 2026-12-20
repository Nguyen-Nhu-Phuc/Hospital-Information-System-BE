namespace MediCore.Domain.Clinical;

public sealed class VitalSign
{
    public Guid Id { get; private set; } = Guid.NewGuid();
    public Guid EncounterId { get; private set; }
    public Guid RecordedBy { get; private set; }
    public DateTimeOffset RecordedAt { get; private set; } = DateTimeOffset.UtcNow;
    public int? SystolicMmHg { get; private set; }
    public int? DiastolicMmHg { get; private set; }
    public int? HeartRatePerMinute { get; private set; }
    public decimal? TemperatureCelsius { get; private set; }
    public int? OxygenSaturationPercent { get; private set; }
    private VitalSign() { }
    public VitalSign(Guid encounterId, Guid recordedBy, int? systolicMmHg, int? diastolicMmHg, int? heartRatePerMinute, decimal? temperatureCelsius, int? oxygenSaturationPercent)
    {
        if (encounterId == Guid.Empty || recordedBy == Guid.Empty) throw new ArgumentException("Encounter and author are required.");
        if (systolicMmHg is < 40 or > 300 || diastolicMmHg is < 20 or > 200 || heartRatePerMinute is < 20 or > 250 || temperatureCelsius is < 25 or > 45 || oxygenSaturationPercent is < 0 or > 100) throw new ArgumentException("Vital sign is outside the accepted data entry range.");
        if (systolicMmHg is int systolic && diastolicMmHg is int diastolic && systolic <= diastolic) throw new ArgumentException("Systolic pressure must exceed diastolic pressure.");
        if (systolicMmHg is null && diastolicMmHg is null && heartRatePerMinute is null && temperatureCelsius is null && oxygenSaturationPercent is null) throw new ArgumentException("At least one vital sign is required.");
        EncounterId = encounterId; RecordedBy = recordedBy; SystolicMmHg = systolicMmHg; DiastolicMmHg = diastolicMmHg; HeartRatePerMinute = heartRatePerMinute; TemperatureCelsius = temperatureCelsius; OxygenSaturationPercent = oxygenSaturationPercent;
    }
}

public sealed class MedicalRecord
{
    public Guid Id { get; private set; } = Guid.NewGuid();
    public Guid EncounterId { get; private set; }
    public Guid AuthorId { get; private set; }
    public string Symptoms { get; private set; } = "";
    public string History { get; private set; } = "";
    public string Examination { get; private set; } = "";
    public string TreatmentNotes { get; private set; } = "";
    public DateTimeOffset CreatedAt { get; private set; } = DateTimeOffset.UtcNow;
    public DateTimeOffset? SignedAt { get; private set; }
    private MedicalRecord() { }
    public MedicalRecord(Guid encounterId, Guid authorId, string symptoms, string history, string examination, string treatmentNotes)
    {
        if (encounterId == Guid.Empty || authorId == Guid.Empty) throw new ArgumentException("Encounter and author are required.");
        EncounterId = encounterId; AuthorId = authorId; Update(authorId, symptoms, history, examination, treatmentNotes);
    }
    public void Update(Guid actorId, string symptoms, string history, string examination, string treatmentNotes)
    {
        if (SignedAt is not null || actorId != AuthorId) throw new InvalidOperationException("Signed record cannot be changed or author does not match.");
        if (string.IsNullOrWhiteSpace(examination) || examination.Length > 8000 || symptoms?.Length > 4000 || history?.Length > 4000 || treatmentNotes?.Length > 8000) throw new ArgumentException("Valid examination text is required.");
        Symptoms = symptoms?.Trim() ?? ""; History = history?.Trim() ?? ""; Examination = examination.Trim(); TreatmentNotes = treatmentNotes?.Trim() ?? "";
    }
    public void Sign(Guid actorId)
    {
        if (SignedAt is not null || actorId != AuthorId) throw new InvalidOperationException("Only the author can sign an unsigned record.");
        SignedAt = DateTimeOffset.UtcNow;
    }
}

public sealed class MedicalRecordVersion
{
    public Guid Id { get; private set; } = Guid.NewGuid();
    public Guid MedicalRecordId { get; private set; }
    public int VersionNumber { get; private set; }
    public Guid AuthorId { get; private set; }
    public string Reason { get; private set; } = "";
    public string Symptoms { get; private set; } = "";
    public string History { get; private set; } = "";
    public string Examination { get; private set; } = "";
    public string TreatmentNotes { get; private set; } = "";
    public DateTimeOffset CreatedAt { get; private set; } = DateTimeOffset.UtcNow;
    private MedicalRecordVersion() { }
    public MedicalRecordVersion(Guid recordId, int versionNumber, Guid authorId, string reason, string symptoms, string history, string examination, string treatmentNotes)
    {
        if (recordId == Guid.Empty || authorId == Guid.Empty || versionNumber < 2 || string.IsNullOrWhiteSpace(reason) || reason.Length > 1000 || string.IsNullOrWhiteSpace(examination) || examination.Length > 8000 || symptoms?.Length > 4000 || history?.Length > 4000 || treatmentNotes?.Length > 8000) throw new ArgumentException("Valid amendment reason and examination are required.");
        MedicalRecordId = recordId; VersionNumber = versionNumber; AuthorId = authorId; Reason = reason.Trim(); Symptoms = symptoms?.Trim() ?? ""; History = history?.Trim() ?? ""; Examination = examination.Trim(); TreatmentNotes = treatmentNotes?.Trim() ?? "";
    }
}

public sealed class Icd10Code
{
    public string Code { get; private set; } = "";
    public string Description { get; private set; } = "";
    private Icd10Code() { }
    public Icd10Code(string code, string description)
    {
        if (string.IsNullOrWhiteSpace(code) || code.Length > 10 || string.IsNullOrWhiteSpace(description) || description.Length > 500) throw new ArgumentException("Valid ICD-10 code and description are required.");
        Code = code.Trim().ToUpperInvariant(); Description = description.Trim();
    }
}

public sealed class Diagnosis
{
    public Guid Id { get; private set; } = Guid.NewGuid();
    public Guid EncounterId { get; private set; }
    public string Icd10Code { get; private set; } = "";
    public string? Note { get; private set; }
    public Guid RecordedBy { get; private set; }
    public DateTimeOffset RecordedAt { get; private set; } = DateTimeOffset.UtcNow;
    private Diagnosis() { }
    public Diagnosis(Guid encounterId, string icd10Code, string? note, Guid recordedBy)
    {
        if (encounterId == Guid.Empty || recordedBy == Guid.Empty || string.IsNullOrWhiteSpace(icd10Code) || icd10Code.Length > 10 || note?.Length > 2000) throw new ArgumentException("Valid diagnosis is required.");
        EncounterId = encounterId; Icd10Code = icd10Code.Trim().ToUpperInvariant(); Note = string.IsNullOrWhiteSpace(note) ? null : note.Trim(); RecordedBy = recordedBy;
    }
}

public sealed class Allergy
{
    public Guid Id { get; private set; } = Guid.NewGuid();
    public Guid PatientId { get; private set; }
    public Guid EncounterId { get; private set; }
    public Guid RecordedBy { get; private set; }
    public string Substance { get; private set; } = "";
    public string Reaction { get; private set; } = "";
    public string Severity { get; private set; } = "";
    public DateTimeOffset RecordedAt { get; private set; } = DateTimeOffset.UtcNow;
    private Allergy() { }
    public Allergy(Guid patientId, Guid encounterId, Guid recordedBy, string substance, string reaction, string severity)
    {
        if (patientId == Guid.Empty || encounterId == Guid.Empty || recordedBy == Guid.Empty ||
            string.IsNullOrWhiteSpace(substance) || substance.Length > 200 ||
            string.IsNullOrWhiteSpace(reaction) || reaction.Length > 500 ||
            severity is not ("Mild" or "Moderate" or "Severe" or "Unknown"))
            throw new ArgumentException("Valid allergy substance, reaction and severity are required.");
        PatientId = patientId; EncounterId = encounterId; RecordedBy = recordedBy;
        Substance = substance.Trim(); Reaction = reaction.Trim(); Severity = severity;
    }
}
