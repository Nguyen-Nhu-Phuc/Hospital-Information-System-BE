using MediCore.Domain.Clinical;
using Xunit;

namespace MediCore.UnitTests;

public sealed class ClinicalTests
{
    [Fact]
    public void Vital_signs_reject_empty_and_invalid_pressure()
    {
        var encounter = Guid.NewGuid(); var nurse = Guid.NewGuid();
        Assert.Throws<ArgumentException>(() => new VitalSign(encounter, nurse, null, null, null, null, null));
        Assert.Throws<ArgumentException>(() => new VitalSign(encounter, nurse, 80, 100, null, null, null));
    }

    [Fact]
    public void Signed_record_is_immutable_and_amendment_keeps_version()
    {
        var doctor = Guid.NewGuid();
        var record = new MedicalRecord(Guid.NewGuid(), doctor, "Symptoms", "History", "Examination", "Treatment");
        record.Sign(doctor);
        Assert.NotNull(record.SignedAt);
        Assert.Throws<InvalidOperationException>(() => record.Update(doctor, "Changed", "History", "Examination", "Treatment"));
        var amendment = new MedicalRecordVersion(record.Id, 2, doctor, "Correction", "New symptoms", "History", "New examination", "Treatment");
        Assert.Equal(2, amendment.VersionNumber);
        Assert.Equal("Examination", record.Examination);
    }

    [Fact]
    public void Only_record_author_can_sign()
    {
        var record = new MedicalRecord(Guid.NewGuid(), Guid.NewGuid(), "", "", "Examination", "");
        Assert.Throws<InvalidOperationException>(() => record.Sign(Guid.NewGuid()));
    }

    [Fact]
    public void Allergy_requires_classified_severity_and_substance()
    {
        var patient = Guid.NewGuid(); var encounter = Guid.NewGuid(); var clinician = Guid.NewGuid();
        Assert.Throws<ArgumentException>(() => new Allergy(patient, encounter, clinician, "", "Rash", "Mild"));
        Assert.Throws<ArgumentException>(() => new Allergy(patient, encounter, clinician, "Penicillin", "Rash", "Critical"));
        var allergy = new Allergy(patient, encounter, clinician, " Penicillin ", "Rash", "Severe");
        Assert.Equal("Penicillin", allergy.Substance);
        Assert.Equal(patient, allergy.PatientId);
    }
}
