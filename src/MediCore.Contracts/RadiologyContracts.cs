using MediCore.Domain.Radiology;

namespace MediCore.Contracts;

public sealed record ImagingServiceCreateRequest(string Code, string Name, ImagingCategory Category, Guid? BillingServiceId = null);
public sealed record ImagingOrderCreateRequest(Guid EncounterId, IReadOnlyList<Guid> ServiceIds);
public sealed record ImagingScheduleRequest(DateTimeOffset ScheduledAt);
public sealed record ImagingReportRequest(string Findings, string Conclusion);
public sealed record ImagingAmendmentRequest(string Findings, string Conclusion, string Reason);
public sealed record ImagingAttachmentRequest(string FileName, string ContentType, string Base64Content);
