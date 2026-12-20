namespace MediCore.Contracts;

public sealed record VitalSignRequest(int? SystolicMmHg, int? DiastolicMmHg, int? HeartRatePerMinute, decimal? TemperatureCelsius, int? OxygenSaturationPercent);
public sealed record ClinicalRecordRequest(string Symptoms, string History, string Examination, string TreatmentNotes);
public sealed record AmendmentRequest(string Reason, string Symptoms, string History, string Examination, string TreatmentNotes);
public sealed record DiagnosisRequest(string Icd10Code, string? Note);
public sealed record AllergyRequest(string Substance, string Reaction, string Severity);
