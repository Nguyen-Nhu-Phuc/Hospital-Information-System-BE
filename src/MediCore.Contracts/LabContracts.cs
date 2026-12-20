namespace MediCore.Contracts;

public sealed record LabTestCreateRequest(string Code, string Name, string Category, string Unit, string ReferenceText, Guid? BillingServiceId = null);
public sealed record LabOrderCreateRequest(Guid EncounterId, IReadOnlyList<Guid> TestIds);
public sealed record LabSampleRequest(string SampleIdentifier);
public sealed record LabResultRequest(string Value);
public sealed record LabAmendmentRequest(string Value, string Reason);
