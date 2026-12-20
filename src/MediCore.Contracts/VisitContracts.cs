using MediCore.Domain.Visits;

namespace MediCore.Contracts;

public sealed record ContactInput(string Name, string Relationship, string Phone);
public sealed record InsuranceInput(string Provider, string PolicyNumber, DateOnly? ExpiresOn);
public sealed record ContactResponse(Guid Id, string Name, string Relationship, string Phone);
public sealed record InsuranceResponse(Guid Id, string Provider, string PolicyNumber, DateOnly? ExpiresOn);
public sealed record PatientCreateRequest(string FullName, DateOnly DateOfBirth, PatientSex Sex, string? Phone, string? Address, ContactInput? EmergencyContact, InsuranceInput? Insurance);
public sealed record PatientUpdateRequest(string FullName, DateOnly DateOfBirth, PatientSex Sex, string? Phone, string? Address);
public sealed record PatientResponse(Guid Id, string Code, string FullName, DateOnly DateOfBirth, PatientSex Sex, string? Phone, string? Address, bool IsArchived);
public sealed record PatientDetailResponse(PatientResponse Patient, IReadOnlyList<ContactResponse> EmergencyContacts, IReadOnlyList<InsuranceResponse> Insurance);
public sealed record AppointmentCreateRequest(Guid PatientId, Guid DepartmentId, Guid DoctorProfileId, DateTimeOffset StartsAt, DateTimeOffset EndsAt);
public sealed record AppointmentRescheduleRequest(DateTimeOffset StartsAt, DateTimeOffset EndsAt);
public sealed record WalkInRequest(Guid PatientId, Guid DepartmentId, Guid? DoctorProfileId);
public sealed record AppointmentResponse(Guid Id, Guid PatientId, Guid DepartmentId, Guid DoctorProfileId, DateTimeOffset StartsAt, DateTimeOffset EndsAt, AppointmentStatus Status);
public sealed record EncounterResponse(Guid Id, Guid PatientId, Guid DepartmentId, Guid? DoctorProfileId, Guid? AppointmentId, EncounterStatus Status, int? QueueNumber);
