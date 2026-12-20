namespace MediCore.Domain.Radiology;

public enum ImagingCategory { XRay, Ultrasound, CT, MRI }
public enum ImagingStatus { Ordered, Scheduled, InProgress, ResultEntered, Verified, Completed, Cancelled }

public sealed class ImagingService
{
    public Guid Id { get; private set; } = Guid.NewGuid();
    public string Code { get; private set; } = "";
    public string Name { get; private set; } = "";
    public ImagingCategory Category { get; private set; }
    public Guid? BillingServiceId { get; private set; }
    public bool IsActive { get; private set; } = true;
    private ImagingService() { }
    public ImagingService(string code, string name, ImagingCategory category, Guid? billingServiceId = null)
    {
        if (string.IsNullOrWhiteSpace(code) || code.Length > 30 || string.IsNullOrWhiteSpace(name) || name.Length > 200 || !Enum.IsDefined(category)) throw new ArgumentException("Valid imaging service is required.");
        if (billingServiceId == Guid.Empty) throw new ArgumentException("Valid billing service is required.");
        Code = code.Trim().ToUpperInvariant(); Name = name.Trim(); Category = category; BillingServiceId = billingServiceId;
    }
}

public sealed class ImagingOrder
{
    public Guid Id { get; private set; } = Guid.NewGuid();
    public Guid EncounterId { get; private set; }
    public Guid OrderedBy { get; private set; }
    public ImagingStatus Status { get; private set; } = ImagingStatus.Ordered;
    public DateTimeOffset OrderedAt { get; private set; } = DateTimeOffset.UtcNow;
    public DateTimeOffset? ScheduledAt { get; private set; }
    public DateTimeOffset? CompletedAt { get; private set; }
    public byte[] RowVersion { get; private set; } = [];
    private ImagingOrder() { }
    public ImagingOrder(Guid encounterId, Guid orderedBy)
    {
        if (encounterId == Guid.Empty || orderedBy == Guid.Empty) throw new ArgumentException("Encounter and ordering doctor are required.");
        EncounterId = encounterId; OrderedBy = orderedBy;
    }
    public void Schedule(DateTimeOffset scheduledAt)
    {
        if (Status != ImagingStatus.Ordered || scheduledAt < DateTimeOffset.UtcNow.AddMinutes(-1)) throw new InvalidOperationException("Ordered examination and future schedule are required.");
        ScheduledAt = scheduledAt; Status = ImagingStatus.Scheduled;
    }
    public void MoveTo(ImagingStatus target)
    {
        var allowed = (Status, target) switch
        {
            (ImagingStatus.Scheduled, ImagingStatus.InProgress) or
            (ImagingStatus.InProgress, ImagingStatus.ResultEntered) or
            (ImagingStatus.ResultEntered, ImagingStatus.Verified) or
            (ImagingStatus.Verified, ImagingStatus.Completed) or
            (ImagingStatus.Ordered, ImagingStatus.Cancelled) => true,
            _ => false
        };
        if (!allowed) throw new InvalidOperationException("Invalid imaging order transition.");
        Status = target;
        if (target == ImagingStatus.Completed) CompletedAt = DateTimeOffset.UtcNow;
    }
}

public sealed class ImagingOrderItem
{
    public Guid Id { get; private set; } = Guid.NewGuid();
    public Guid ImagingOrderId { get; private set; }
    public Guid ImagingServiceId { get; private set; }
    private ImagingOrderItem() { }
    public ImagingOrderItem(Guid orderId, Guid serviceId)
    {
        if (orderId == Guid.Empty || serviceId == Guid.Empty) throw new ArgumentException("Order and imaging service are required.");
        ImagingOrderId = orderId; ImagingServiceId = serviceId;
    }
}

public sealed class ImagingReport
{
    public Guid Id { get; private set; } = Guid.NewGuid();
    public Guid ImagingOrderId { get; private set; }
    public string Findings { get; private set; } = "";
    public string Conclusion { get; private set; } = "";
    public Guid AuthorId { get; private set; }
    public DateTimeOffset CreatedAt { get; private set; } = DateTimeOffset.UtcNow;
    public Guid? VerifiedBy { get; private set; }
    public DateTimeOffset? VerifiedAt { get; private set; }
    private ImagingReport() { }
    public ImagingReport(Guid orderId, string findings, string conclusion, Guid authorId)
    {
        if (orderId == Guid.Empty || authorId == Guid.Empty || string.IsNullOrWhiteSpace(findings) || findings.Length > 8000 || string.IsNullOrWhiteSpace(conclusion) || conclusion.Length > 4000) throw new ArgumentException("Valid imaging findings and conclusion are required.");
        ImagingOrderId = orderId; Findings = findings.Trim(); Conclusion = conclusion.Trim(); AuthorId = authorId;
    }
    public void Verify(Guid actorId)
    {
        if (VerifiedAt is not null || actorId == Guid.Empty || actorId == AuthorId) throw new InvalidOperationException("Separate verifier required for an unverified report.");
        VerifiedBy = actorId; VerifiedAt = DateTimeOffset.UtcNow;
    }
}

public sealed class ImagingReportAmendment
{
    public Guid Id { get; private set; } = Guid.NewGuid();
    public Guid ImagingReportId { get; private set; }
    public int VersionNumber { get; private set; }
    public string Findings { get; private set; } = "";
    public string Conclusion { get; private set; } = "";
    public string Reason { get; private set; } = "";
    public Guid AuthorId { get; private set; }
    public DateTimeOffset CreatedAt { get; private set; } = DateTimeOffset.UtcNow;
    private ImagingReportAmendment() { }
    public ImagingReportAmendment(Guid reportId, int versionNumber, string findings, string conclusion, string reason, Guid authorId)
    {
        if (reportId == Guid.Empty || versionNumber < 2 || string.IsNullOrWhiteSpace(findings) || findings.Length > 8000 || string.IsNullOrWhiteSpace(conclusion) || conclusion.Length > 4000 || string.IsNullOrWhiteSpace(reason) || reason.Length > 1000 || authorId == Guid.Empty) throw new ArgumentException("Valid imaging amendment is required.");
        ImagingReportId = reportId; VersionNumber = versionNumber; Findings = findings.Trim(); Conclusion = conclusion.Trim(); Reason = reason.Trim(); AuthorId = authorId;
    }
}

public sealed class ImagingAttachment
{
    public Guid Id { get; private set; } = Guid.NewGuid();
    public Guid ImagingOrderId { get; private set; }
    public string FileName { get; private set; } = "";
    public string ContentType { get; private set; } = "";
    public byte[] Content { get; private set; } = [];
    public Guid UploadedBy { get; private set; }
    public DateTimeOffset UploadedAt { get; private set; } = DateTimeOffset.UtcNow;
    private ImagingAttachment() { }
    public ImagingAttachment(Guid orderId, string fileName, string contentType, byte[] content, Guid uploadedBy)
    {
        if (orderId == Guid.Empty || uploadedBy == Guid.Empty || string.IsNullOrWhiteSpace(fileName) || fileName.Length > 120 || Path.GetFileName(fileName) != fileName || fileName.Contains("..", StringComparison.Ordinal) || contentType is not ("application/pdf" or "image/png" or "image/jpeg") || content is null || content.Length is < 1 or > 5_000_000) throw new ArgumentException("Allowed PDF, PNG or JPEG attachment up to 5 MB is required.");
        var extension = Path.GetExtension(fileName);
        if (contentType == "application/pdf" && !extension.Equals(".pdf", StringComparison.OrdinalIgnoreCase) ||
            contentType == "image/png" && !extension.Equals(".png", StringComparison.OrdinalIgnoreCase) ||
            contentType == "image/jpeg" && !extension.Equals(".jpg", StringComparison.OrdinalIgnoreCase) && !extension.Equals(".jpeg", StringComparison.OrdinalIgnoreCase))
            throw new ArgumentException("Attachment extension does not match its content type.");
        var signatureMatches = contentType switch
        {
            "application/pdf" => content.Length >= 5 && content.AsSpan(0, 5).SequenceEqual("%PDF-"u8),
            "image/png" => content.Length >= 8 && content.AsSpan(0, 8).SequenceEqual(new byte[] { 137, 80, 78, 71, 13, 10, 26, 10 }),
            "image/jpeg" => content.Length >= 3 && content[0] == 255 && content[1] == 216 && content[2] == 255,
            _ => false
        };
        if (!signatureMatches) throw new ArgumentException("Attachment signature does not match its content type.");
        ImagingOrderId = orderId; FileName = fileName; ContentType = contentType; Content = content.ToArray(); UploadedBy = uploadedBy;
    }
}
