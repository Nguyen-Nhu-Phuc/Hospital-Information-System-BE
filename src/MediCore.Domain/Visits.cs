namespace MediCore.Domain.Visits;

public enum PatientSex { Female, Male, Other, Unknown }
public enum AppointmentStatus { Scheduled, CheckedIn, Cancelled, NoShow, Completed }
public enum EncounterStatus { Registered, Waiting, InProgress, AwaitingResults, ReadyForDischarge, Completed, Cancelled }

public sealed class Patient
{
    public Guid Id { get; private set; } = Guid.NewGuid();
    public string Code { get; private set; } = "P" + Guid.NewGuid().ToString("N")[..12].ToUpperInvariant();
    public string FullName { get; private set; } = "";
    public DateOnly DateOfBirth { get; private set; }
    public PatientSex Sex { get; private set; }
    public string? Phone { get; private set; }
    public string? Address { get; private set; }
    public bool IsArchived { get; private set; }
    public DateTimeOffset CreatedAt { get; private set; } = DateTimeOffset.UtcNow;
    private Patient() { }
    public Patient(string fullName, DateOnly dateOfBirth, PatientSex sex, string? phone, string? address) => Update(fullName, dateOfBirth, sex, phone, address);
    public void Update(string fullName, DateOnly dateOfBirth, PatientSex sex, string? phone, string? address)
    {
        if (IsArchived) throw new InvalidOperationException("Archived patient cannot be modified.");
        if (string.IsNullOrWhiteSpace(fullName) || fullName.Length > 200) throw new ArgumentException("Valid patient name is required.");
        if (dateOfBirth > DateOnly.FromDateTime(DateTime.UtcNow) || dateOfBirth.Year < 1900) throw new ArgumentException("Invalid date of birth.");
        if (!Enum.IsDefined(sex)) throw new ArgumentException("Invalid patient sex.");
        if (phone?.Length > 30 || address?.Length > 500) throw new ArgumentException("Patient contact field is too long.");
        FullName = fullName.Trim(); DateOfBirth = dateOfBirth; Sex = sex; Phone = BlankToNull(phone); Address = BlankToNull(address);
    }
    public void Archive() => IsArchived = true;
    private static string? BlankToNull(string? value) => string.IsNullOrWhiteSpace(value) ? null : value.Trim();
}

public sealed class PatientContact
{
    public Guid Id { get; private set; } = Guid.NewGuid();
    public Guid PatientId { get; private set; }
    public string Name { get; private set; } = "";
    public string Relationship { get; private set; } = "";
    public string Phone { get; private set; } = "";
    private PatientContact() { }
    public PatientContact(Guid patientId, string name, string relationship, string phone)
    {
        PatientId = patientId; Update(name, relationship, phone);
    }
    public void Update(string name, string relationship, string phone)
    {
        if (PatientId == Guid.Empty || string.IsNullOrWhiteSpace(name) || string.IsNullOrWhiteSpace(relationship) || string.IsNullOrWhiteSpace(phone) || name.Length > 200 || relationship.Length > 100 || phone.Length > 30) throw new ArgumentException("Valid emergency contact is required.");
        Name = name.Trim(); Relationship = relationship.Trim(); Phone = phone.Trim();
    }
}

public sealed class PatientInsurance
{
    public Guid Id { get; private set; } = Guid.NewGuid();
    public Guid PatientId { get; private set; }
    public string Provider { get; private set; } = "";
    public string PolicyNumber { get; private set; } = "";
    public DateOnly? ExpiresOn { get; private set; }
    private PatientInsurance() { }
    public PatientInsurance(Guid patientId, string provider, string policyNumber, DateOnly? expiresOn)
    {
        PatientId = patientId; Update(provider, policyNumber, expiresOn);
    }
    public void Update(string provider, string policyNumber, DateOnly? expiresOn)
    {
        if (PatientId == Guid.Empty || string.IsNullOrWhiteSpace(provider) || string.IsNullOrWhiteSpace(policyNumber) || provider.Length > 200 || policyNumber.Length > 100) throw new ArgumentException("Valid insurance is required.");
        Provider = provider.Trim(); PolicyNumber = policyNumber.Trim(); ExpiresOn = expiresOn;
    }
}

public sealed class Appointment
{
    public Guid Id { get; private set; } = Guid.NewGuid();
    public Guid PatientId { get; private set; }
    public Guid DepartmentId { get; private set; }
    public Guid DoctorProfileId { get; private set; }
    public DateTimeOffset StartsAt { get; private set; }
    public DateTimeOffset EndsAt { get; private set; }
    public AppointmentStatus Status { get; private set; } = AppointmentStatus.Scheduled;
    public byte[] RowVersion { get; private set; } = [];
    private Appointment() { }
    public Appointment(Guid patientId, Guid departmentId, Guid doctorProfileId, DateTimeOffset startsAt, DateTimeOffset endsAt)
    {
        if (patientId == Guid.Empty || departmentId == Guid.Empty || doctorProfileId == Guid.Empty) throw new ArgumentException("Invalid appointment patient or assignment.");
        ValidatePeriod(startsAt, endsAt);
        PatientId = patientId; DepartmentId = departmentId; DoctorProfileId = doctorProfileId; StartsAt = startsAt.ToUniversalTime(); EndsAt = endsAt.ToUniversalTime();
    }
    public void Reschedule(DateTimeOffset startsAt, DateTimeOffset endsAt)
    {
        if (Status != AppointmentStatus.Scheduled) throw new InvalidOperationException("Only scheduled appointments can be rescheduled.");
        ValidatePeriod(startsAt, endsAt);
        StartsAt = startsAt.ToUniversalTime(); EndsAt = endsAt.ToUniversalTime();
    }
    private static void ValidatePeriod(DateTimeOffset startsAt, DateTimeOffset endsAt)
    {
        if (endsAt <= startsAt || startsAt < DateTimeOffset.UtcNow.AddMinutes(-5) || endsAt - startsAt > TimeSpan.FromHours(8)) throw new ArgumentException("Invalid appointment time.");
    }
    public void CheckIn()
    {
        if (Status != AppointmentStatus.Scheduled) throw new InvalidOperationException("Only scheduled appointments can check in.");
        var now = DateTimeOffset.UtcNow;
        if (now < StartsAt.AddHours(-2) || now > EndsAt) throw new InvalidOperationException("Check-in is outside the appointment window.");
        Status = AppointmentStatus.CheckedIn;
    }
    public void Cancel() { if (Status != AppointmentStatus.Scheduled) throw new InvalidOperationException("Only scheduled appointments can be cancelled."); Status = AppointmentStatus.Cancelled; }
    public void MarkNoShow() { if (Status != AppointmentStatus.Scheduled || DateTimeOffset.UtcNow <= EndsAt) throw new InvalidOperationException("Only elapsed scheduled appointments can be no-show."); Status = AppointmentStatus.NoShow; }
    public void Complete() { if (Status != AppointmentStatus.CheckedIn) throw new InvalidOperationException("Appointment is not checked in."); Status = AppointmentStatus.Completed; }
}

public sealed class Encounter
{
    public Guid Id { get; private set; } = Guid.NewGuid();
    public Guid PatientId { get; private set; }
    public Guid DepartmentId { get; private set; }
    public Guid? DoctorProfileId { get; private set; }
    public Guid? AppointmentId { get; private set; }
    public EncounterStatus Status { get; private set; } = EncounterStatus.Registered;
    public DateTimeOffset CreatedAt { get; private set; } = DateTimeOffset.UtcNow;
    public byte[] RowVersion { get; private set; } = [];
    private Encounter() { }
    public Encounter(Guid patientId, Guid departmentId, Guid? doctorProfileId, Guid? appointmentId)
    {
        if (patientId == Guid.Empty || departmentId == Guid.Empty) throw new ArgumentException("Patient and department are required.");
        PatientId = patientId; DepartmentId = departmentId; DoctorProfileId = doctorProfileId; AppointmentId = appointmentId;
    }
    public void MoveTo(EncounterStatus target)
    {
        var allowed = (Status, target) switch
        {
            (EncounterStatus.Registered, EncounterStatus.Waiting) or (EncounterStatus.Registered, EncounterStatus.Cancelled) => true,
            (EncounterStatus.Waiting, EncounterStatus.InProgress) or (EncounterStatus.Waiting, EncounterStatus.Cancelled) => true,
            (EncounterStatus.InProgress, EncounterStatus.AwaitingResults) or (EncounterStatus.InProgress, EncounterStatus.ReadyForDischarge) => true,
            (EncounterStatus.AwaitingResults, EncounterStatus.ReadyForDischarge) => true,
            (EncounterStatus.ReadyForDischarge, EncounterStatus.Completed) => true,
            _ => false
        };
        if (!allowed) throw new InvalidOperationException($"Cannot move encounter from {Status} to {target}.");
        Status = target;
    }
}

public sealed class QueueTicket
{
    public Guid Id { get; private set; } = Guid.NewGuid();
    public Guid EncounterId { get; private set; }
    public Guid DepartmentId { get; private set; }
    public DateOnly BusinessDate { get; private set; }
    public int Number { get; private set; }
    private QueueTicket() { }
    public QueueTicket(Guid encounterId, Guid departmentId, DateOnly businessDate, int number)
    {
        if (encounterId == Guid.Empty || departmentId == Guid.Empty || number < 1) throw new ArgumentException("Invalid queue ticket.");
        EncounterId = encounterId; DepartmentId = departmentId; BusinessDate = businessDate; Number = number;
    }
}

public sealed class EncounterStatusHistory
{
    public Guid Id { get; private set; } = Guid.NewGuid();
    public Guid EncounterId { get; private set; }
    public EncounterStatus From { get; private set; }
    public EncounterStatus To { get; private set; }
    public Guid ActorId { get; private set; }
    public DateTimeOffset OccurredAt { get; private set; } = DateTimeOffset.UtcNow;
    private EncounterStatusHistory() { }
    public EncounterStatusHistory(Guid encounterId, EncounterStatus from, EncounterStatus to, Guid actorId)
    {
        if (encounterId == Guid.Empty || actorId == Guid.Empty) throw new ArgumentException("Encounter and actor are required.");
        EncounterId = encounterId; From = from; To = to; ActorId = actorId;
    }
}
