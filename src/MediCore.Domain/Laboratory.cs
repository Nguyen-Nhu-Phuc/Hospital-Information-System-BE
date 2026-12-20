namespace MediCore.Domain.Laboratory;

public enum LabOrderStatus { Ordered, SampleCollected, Processing, ResultEntered, Verified, Completed, Cancelled }

public sealed class LabTest
{
    public Guid Id { get; private set; } = Guid.NewGuid();
    public string Code { get; private set; } = "";
    public string Name { get; private set; } = "";
    public string Category { get; private set; } = "";
    public string Unit { get; private set; } = "";
    public string ReferenceText { get; private set; } = "";
    public Guid? BillingServiceId { get; private set; }
    public bool IsActive { get; private set; } = true;
    private LabTest() { }
    public LabTest(string code, string name, string category, string unit, string referenceText, Guid? billingServiceId = null)
    {
        if (string.IsNullOrWhiteSpace(code) || code.Length > 30 || string.IsNullOrWhiteSpace(name) || name.Length > 200 || string.IsNullOrWhiteSpace(category) || category.Length > 100 || string.IsNullOrWhiteSpace(unit) || unit.Length > 50 || referenceText is null || referenceText.Length > 500) throw new ArgumentException("Valid laboratory catalog entry is required.");
        if (billingServiceId == Guid.Empty) throw new ArgumentException("Valid billing service is required.");
        Code = code.Trim().ToUpperInvariant(); Name = name.Trim(); Category = category.Trim(); Unit = unit.Trim(); ReferenceText = referenceText.Trim(); BillingServiceId = billingServiceId;
    }
}

public sealed class LabOrder
{
    public Guid Id { get; private set; } = Guid.NewGuid();
    public Guid EncounterId { get; private set; }
    public Guid OrderedBy { get; private set; }
    public LabOrderStatus Status { get; private set; } = LabOrderStatus.Ordered;
    public DateTimeOffset OrderedAt { get; private set; } = DateTimeOffset.UtcNow;
    public DateTimeOffset? CompletedAt { get; private set; }
    public byte[] RowVersion { get; private set; } = [];
    private LabOrder() { }
    public LabOrder(Guid encounterId, Guid orderedBy)
    {
        if (encounterId == Guid.Empty || orderedBy == Guid.Empty) throw new ArgumentException("Encounter and ordering doctor are required.");
        EncounterId = encounterId; OrderedBy = orderedBy;
    }
    public void MoveTo(LabOrderStatus target)
    {
        var valid = (Status, target) switch
        {
            (LabOrderStatus.Ordered, LabOrderStatus.SampleCollected) or
            (LabOrderStatus.SampleCollected, LabOrderStatus.Processing) or
            (LabOrderStatus.Processing, LabOrderStatus.ResultEntered) or
            (LabOrderStatus.ResultEntered, LabOrderStatus.Verified) or
            (LabOrderStatus.Verified, LabOrderStatus.Completed) or
            (LabOrderStatus.Ordered, LabOrderStatus.Cancelled) => true,
            _ => false
        };
        if (!valid) throw new InvalidOperationException("Invalid laboratory order transition.");
        Status = target;
        if (target == LabOrderStatus.Completed) CompletedAt = DateTimeOffset.UtcNow;
    }
}

public sealed class LabOrderItem
{
    public Guid Id { get; private set; } = Guid.NewGuid();
    public Guid LabOrderId { get; private set; }
    public Guid LabTestId { get; private set; }
    public string? SampleIdentifier { get; private set; }
    public DateTimeOffset? CollectedAt { get; private set; }
    public Guid? CollectedBy { get; private set; }
    public string? ResultValue { get; private set; }
    public string? ResultUnit { get; private set; }
    public string? ReferenceText { get; private set; }
    public Guid? EnteredBy { get; private set; }
    public DateTimeOffset? EnteredAt { get; private set; }
    public Guid? VerifiedBy { get; private set; }
    public DateTimeOffset? VerifiedAt { get; private set; }
    private LabOrderItem() { }
    public LabOrderItem(Guid orderId, Guid testId)
    {
        if (orderId == Guid.Empty || testId == Guid.Empty) throw new ArgumentException("Order and test are required.");
        LabOrderId = orderId; LabTestId = testId;
    }
    public void Collect(string sampleIdentifier, Guid actorId)
    {
        if (CollectedAt is not null || actorId == Guid.Empty || string.IsNullOrWhiteSpace(sampleIdentifier) || sampleIdentifier.Length > 100) throw new InvalidOperationException("Valid sample identifier and collector are required.");
        SampleIdentifier = sampleIdentifier.Trim(); CollectedBy = actorId; CollectedAt = DateTimeOffset.UtcNow;
    }
    public void EnterResult(string value, string unit, string referenceText, Guid actorId)
    {
        if (CollectedAt is null || VerifiedAt is not null || actorId == Guid.Empty || string.IsNullOrWhiteSpace(value) || value.Length > 1000 || string.IsNullOrWhiteSpace(unit) || unit.Length > 50 || referenceText is null || referenceText.Length > 500) throw new InvalidOperationException("Collected sample and valid result are required.");
        ResultValue = value.Trim(); ResultUnit = unit.Trim(); ReferenceText = referenceText.Trim(); EnteredBy = actorId; EnteredAt = DateTimeOffset.UtcNow;
    }
    public void Verify(Guid actorId)
    {
        if (EnteredAt is null || VerifiedAt is not null || actorId == Guid.Empty || actorId == EnteredBy) throw new InvalidOperationException("A separate authorized verifier must verify an entered result.");
        VerifiedBy = actorId; VerifiedAt = DateTimeOffset.UtcNow;
    }
}

public sealed class LabResultAmendment
{
    public Guid Id { get; private set; } = Guid.NewGuid();
    public Guid LabOrderItemId { get; private set; }
    public int VersionNumber { get; private set; }
    public string PreviousValue { get; private set; } = "";
    public string NewValue { get; private set; } = "";
    public string Reason { get; private set; } = "";
    public Guid AuthorId { get; private set; }
    public DateTimeOffset CreatedAt { get; private set; } = DateTimeOffset.UtcNow;
    private LabResultAmendment() { }
    public LabResultAmendment(Guid itemId, int versionNumber, string previousValue, string newValue, string reason, Guid authorId)
    {
        if (itemId == Guid.Empty || versionNumber < 2 || string.IsNullOrWhiteSpace(previousValue) || previousValue.Length > 1000 || string.IsNullOrWhiteSpace(newValue) || newValue.Length > 1000 || string.IsNullOrWhiteSpace(reason) || reason.Length > 1000 || authorId == Guid.Empty) throw new ArgumentException("Valid result amendment is required.");
        LabOrderItemId = itemId; VersionNumber = versionNumber; PreviousValue = previousValue.Trim(); NewValue = newValue.Trim(); Reason = reason.Trim(); AuthorId = authorId;
    }
}
